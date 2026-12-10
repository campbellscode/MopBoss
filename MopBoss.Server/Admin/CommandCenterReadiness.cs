using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Configuration;
using MopBoss.Server.Data;

namespace MopBoss.Server.Admin;

/// <summary>What the readiness check found.</summary>
public enum CommandCenterState
{
    Ready,
    /// <summary>Connected, but migrations this build expects have not been applied.</summary>
    NotSetUp,
    /// <summary>The database refused the API's sign-in or permissions (a configuration problem).</summary>
    AccessDenied,
    /// <summary>The database could not be reached, or did not answer in time.</summary>
    Unreachable,
    /// <summary>
    /// The server says this connection is in a database other than the one this environment
    /// must use (MB-Dev for development, MB-Prod for production). Never treated as ready.
    /// </summary>
    WrongDatabase,
}

/// <summary>
/// Whether the Command Center's database is set up: every migration this build expects has
/// been applied (the sign-in tables and the Data Protection key ring included). A "ready"
/// answer is kept; any other answer is re-checked at most every 15 seconds, so applying the
/// migrations or fixing the connection takes effect without restarting the API.
/// A database the API can't sign in to or reach is reported as such, never as missing
/// migrations, and one check never takes longer than <see cref="DefaultCheckTimeout"/>.
/// </summary>
public sealed class CommandCenterReadiness(
    IServiceScopeFactory scopes, TimeProvider clock, ILogger<CommandCenterReadiness> logger, TimeSpan? checkTimeout = null,
    string? expectedDatabase = null)
{
    public static readonly TimeSpan DefaultCheckTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RecheckAfter = TimeSpan.FromSeconds(15);

    /// <summary>SQL errors that mean the API's database account is wrong, not that the database is down.</summary>
    private static readonly HashSet<int> AccessErrors =
    [
        18456, // login failed (wrong user or password)
        18452, // login from an untrusted domain
        18486, // account locked out
        18487, 18488, // password expired / must be changed
        4060,  // cannot open the database requested by the login
        916,   // server principal can't access the database
        229, 230, 262, 297, 300, // permission denied
    ];

    private readonly TimeSpan _checkTimeout = checkTimeout ?? DefaultCheckTimeout;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile CommandCenterState _state = CommandCenterState.Unreachable;
    private DateTimeOffset _checkedAt = DateTimeOffset.MinValue;

    public async Task<CommandCenterState> CheckAsync(CancellationToken ct)
    {
        if (_state == CommandCenterState.Ready) return _state;
        if (clock.GetUtcNow() - _checkedAt < RecheckAfter) return _state;
        // Another request is already checking: wait for its answer, never longer than one check.
        if (!await _gate.WaitAsync(_checkTimeout, ct)) return _state;
        try
        {
            if (_state == CommandCenterState.Ready || clock.GetUtcNow() - _checkedAt < RecheckAfter) return _state;
            _checkedAt = clock.GetUtcNow();
            return _state = await ProbeAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<CommandCenterState> ProbeAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MopBossDbContext>();
        if (!db.Database.IsRelational()) return CommandCenterState.Ready;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_checkTimeout);
        try
        {
            // One plain sign-in first, outside EF's retry policy (which retries "login failed"),
            // so a wrong password or missing permission is reported at once as what it is.
            await using (var probe = new SqlConnection(db.Database.GetConnectionString()))
            {
                await probe.OpenAsync(timeout.Token).WaitAsync(_checkTimeout, ct);

                // The database the server says this connection is in must be exactly the one this
                // environment may use. The connection string was checked at startup; this checks
                // what the server actually did with it.
                var expected = expectedDatabase ?? StartupValidation.ExpectedDatabase(
                    scope.ServiceProvider.GetRequiredService<IHostEnvironment>().EnvironmentName);
                if (expected is not null)
                {
                    await using var which = probe.CreateCommand();
                    which.CommandText = "SELECT DB_NAME()";
                    var actual = await which.ExecuteScalarAsync(timeout.Token).WaitAsync(_checkTimeout, ct) as string;
                    if (!string.Equals(actual, expected, StringComparison.Ordinal))
                    {
                        logger.LogCritical(
                            "The Command Center is switched off: this environment must use {Expected}, but the database " +
                            "server reports {Actual}. Check the connection string in the server's settings file.",
                            expected, actual ?? "(none)");
                        return CommandCenterState.WrongDatabase;
                    }
                }
            }
            var pending = (await db.Database.GetPendingMigrationsAsync(timeout.Token).WaitAsync(_checkTimeout, ct)).Count();
            if (pending == 0) return CommandCenterState.Ready;
            logger.LogError(
                "The Command Center is unavailable: {Pending} database migration(s) have not been applied. " +
                "Apply the reviewed migrations (database/Invoke-MopBossMigration.ps1).", pending);
            return CommandCenterState.NotSetUp;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogError("The Command Center is unavailable: its database did not answer within {Seconds} seconds.", _checkTimeout.TotalSeconds);
            return CommandCenterState.Unreachable;
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or TimeoutException)
        {
            var sql = FindSqlException(ex);
            if (sql is not null && AccessErrors.Contains(sql.Number))
            {
                logger.LogError(
                    "The Command Center is unavailable: the database refused the API's account (SQL error {Number}). " +
                    "Check the connection string's user, password and permissions.", sql.Number);
                return CommandCenterState.AccessDenied;
            }
            logger.LogError("The Command Center is unavailable: its database can't be reached ({Error}).",
                CommandCenterReadinessMiddleware.Describe(ex));
            return CommandCenterState.Unreachable;
        }
    }

    private static SqlException? FindSqlException(Exception ex)
    {
        for (var e = (Exception?)ex; e is not null; e = e.InnerException)
            if (e is SqlException sql) return sql;
        return null;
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

    public const string WrongDatabase =
        "The Command Center is switched off because it is connected to the wrong database for this site. " +
        "Ask whoever looks after your website to check the server's database settings.";

    public const string DatabaseAccess =
        "The Command Center can't sign in to its database. Ask whoever looks after your website " +
        "to check the database account and its permissions, then try again.";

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
            var state = await readiness.CheckAsync(context.RequestAborted);
            if (state != CommandCenterState.Ready)
            {
                await UnavailableAsync(context, state switch
                {
                    CommandCenterState.NotSetUp => NotSetUp,
                    CommandCenterState.AccessDenied => DatabaseAccess,
                    CommandCenterState.WrongDatabase => WrongDatabase,
                    _ => DatabaseDown,
                });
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

    internal static string Describe(Exception ex)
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
