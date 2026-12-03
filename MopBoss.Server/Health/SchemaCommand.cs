using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Data;

namespace MopBoss.Server.Health;

/// <summary>
/// `MopBoss.Server check-schema`: run by the deployment scripts with a NEW build, before any
/// traffic is switched to it. Succeeds (exit 0) only when the database has exactly the
/// migrations this build expects, the same rule as the readiness check. Never applies or
/// reverses migrations. Prints migration names and counts only, never connection details.
/// </summary>
public static class SchemaCommand
{
    public const string Name = "check-schema";
    public const int Mismatch = 3;
    public const int Unavailable = 4;

    public static async Task<int> RunAsync(IServiceProvider services, TextWriter output)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MopBossDbContext>();
        var expected = db.Database.GetMigrations().ToList();
        List<string> applied;
        try
        {
            applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        }
        catch (Exception)
        {
            await output.WriteLineAsync("Database unavailable: the schema could not be read.");
            return Unavailable;
        }

        var pending = expected.Except(applied).ToList();
        var unknown = applied.Except(expected).ToList();
        await output.WriteLineAsync($"This build expects {expected.Count} migration(s); the database has {applied.Count}.");
        foreach (var m in pending) await output.WriteLineAsync($"  not applied to the database: {m}");
        foreach (var m in unknown) await output.WriteLineAsync($"  applied but unknown to this build: {m}");
        if (pending.Count == 0 && unknown.Count == 0)
        {
            await output.WriteLineAsync("Schema matches this build.");
            return 0;
        }
        await output.WriteLineAsync("Schema does not match this build. Nothing was changed.");
        return Mismatch;
    }
}
