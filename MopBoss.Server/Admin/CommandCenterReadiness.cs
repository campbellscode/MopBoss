using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Data;

namespace MopBoss.Server.Admin;

/// <summary>
/// Whether the Command Center's database is set up: every migration this build expects has
/// been applied (the sign-in tables and the Data Protection key ring included). A "ready"
/// answer is kept; a "not ready" answer is re-checked at most every 15 seconds, so applying
/// the migrations takes effect without restarting the API.
/// </summary>
public sealed class CommandCenterReadiness(IServiceScopeFactory scopes, TimeProvider clock, ILogger<CommandCenterReadiness> logger)
{
    private static readonly TimeSpan RecheckAfter = TimeSpan.FromSeconds(15);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _ready;
    private DateTimeOffset _checkedAt = DateTimeOffset.MinValue;

    public async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        if (_ready) return true;
        if (clock.GetUtcNow() - _checkedAt < RecheckAfter) return false;
        await _gate.WaitAsync(ct);
        try
        {
            if (_ready || clock.GetUtcNow() - _checkedAt < RecheckAfter) return _ready;
            _checkedAt = clock.GetUtcNow();
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MopBossDbContext>();
            if (!db.Database.IsRelational()) return _ready = true;
            try
            {
                var pending = (await db.Database.GetPendingMigrationsAsync(ct)).Count();
                if (pending == 0) return _ready = true;
                logger.LogError(
                    "The Command Center is unavailable: {Pending} database migration(s) have not been applied. " +
                    "Apply the reviewed migrations (database/Invoke-MopBossMigration.ps1).", pending);
            }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException or TimeoutException)
            {
                logger.LogError("The Command Center is unavailable: its database can't be reached ({Error}).", ex.GetType().Name);
            }
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }
}

public static class CommandCenterReadinessMiddleware
{
    public const string Code = "admin-unavailable";

    public const string NotSetUp =
        "The Command Center isn't set up yet: its database still needs updating. " +
        "Ask whoever looks after your website to apply the database updates, then try again.";

    public const string DatabaseDown =
        "The Command Center can't reach its database right now. Please try again in a few minutes.";

    /// <summary>
    /// Runs before authentication for /api/admin: answers 503 with a plain message while the
    /// database isn't set up (so no cookie or antiforgery code touches a missing key ring),
    /// and turns database or key-ring failures into the same safe 503 instead of an error page.
    /// Nothing is relaxed: requests that get past this still go through every normal check.
    /// </summary>
    public static void UseCommandCenterReadiness(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/api/admin"))
            {
                await next();
                return;
            }
            var readiness = context.RequestServices.GetRequiredService<CommandCenterReadiness>();
            if (!await readiness.IsReadyAsync(context.RequestAborted))
            {
                await UnavailableAsync(context, NotSetUp);
                return;
            }
            try
            {
                await next();
            }
            catch (Exception ex) when (IsStorageFailure(ex) && !context.Response.HasStarted)
            {
                app.Logger.LogError("Command Center request failed because storage was unavailable ({Error}).", Describe(ex));
                await UnavailableAsync(context, DatabaseDown);
            }
        });
    }

    /// <summary>A database or Data Protection key-ring failure, possibly wrapped.</summary>
    public static bool IsStorageFailure(Exception ex)
    {
        for (var e = (Exception?)ex; e is not null; e = e.InnerException)
            if (e is SqlException or CryptographicException or TimeoutException) return true;
        return false;
    }

    private static string Describe(Exception ex)
    {
        var names = new List<string>();
        for (var e = (Exception?)ex; e is not null; e = e.InnerException)
            names.Add(e is SqlException sql ? $"SqlException {sql.Number}" : e.GetType().Name);
        return string.Join(" <- ", names);
    }

    private static async Task UnavailableAsync(HttpContext context, string detail)
    {
        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.CacheControl = "no-store, private";
        context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        context.Response.Headers.RetryAfter = "30";
        await context.Response.WriteAsJsonAsync(new
        {
            title = "The Command Center isn't available",
            detail,
            status = 503,
            code = Code,
        });
    }
}
