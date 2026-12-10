using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MopBoss.Server.Data;

namespace MopBoss.Server.Admin;

/// <summary>
/// Per-device sign-in sessions. Each authentication cookie carries a session id; every
/// request checks that the session still exists, is not revoked, and is within the idle and
/// absolute limits. This is what makes "sign out this device" and "sign out everywhere" work.
/// </summary>
public sealed class AdminSessions(MopBossDbContext db, TimeProvider clock, IOptions<AdminOptions> options)
{
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    public async Task<AdminSession> StartAsync(Guid userId, HttpContext http)
    {
        var now = clock.GetUtcNow();
        var session = new AdminSession
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CreatedAtUtc = now,
            LastSeenAtUtc = now,
            Device = DescribeDevice(http.Request.Headers.UserAgent.ToString()),
            Network = Truncate(http.Connection.RemoteIpAddress),
        };
        db.AdminSessions.Add(session);
        await db.SaveChangesAsync();
        return session;
    }

    /// <summary>True if the principal's session may continue. Records activity at most once a minute.</summary>
    public async Task<bool> IsValidAsync(ClaimsPrincipal principal)
    {
        if (!TryIds(principal, out var userId, out var sessionId)) return false;
        var session = await db.AdminSessions.SingleOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId);
        if (session is null || session.RevokedAtUtc is not null) return false;

        var now = clock.GetUtcNow();
        var o = options.Value;
        if (now - session.CreatedAtUtc > TimeSpan.FromHours(o.AbsoluteLifetimeHours)
            || now - session.LastSeenAtUtc > TimeSpan.FromMinutes(o.IdleTimeoutMinutes))
        {
            session.RevokedAtUtc = now;
            await db.SaveChangesAsync();
            return false;
        }
        if (now - session.LastSeenAtUtc > TouchInterval)
        {
            session.LastSeenAtUtc = now;
            await db.SaveChangesAsync();
        }
        return true;
    }

    public Task<List<AdminSession>> ListActiveAsync(Guid userId) =>
        db.AdminSessions.AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAtUtc == null)
            .OrderByDescending(s => s.LastSeenAtUtc)
            .ToListAsync();

    public async Task<bool> RevokeAsync(Guid userId, Guid sessionId)
    {
        var now = clock.GetUtcNow();
        return await db.AdminSessions
            .Where(s => s.Id == sessionId && s.UserId == userId && s.RevokedAtUtc == null)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RevokedAtUtc, now)) == 1;
    }

    public Task<int> RevokeAllAsync(Guid userId, Guid? except = null)
    {
        var now = clock.GetUtcNow();
        return db.AdminSessions
            .Where(s => s.UserId == userId && s.RevokedAtUtc == null && (except == null || s.Id != except))
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RevokedAtUtc, now));
    }

    public static Guid? CurrentSessionId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(AdminClaims.SessionId), out var id) ? id : null;

    public static bool TryIds(ClaimsPrincipal principal, out Guid userId, out Guid sessionId)
    {
        sessionId = Guid.Empty;
        return Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out userId)
               && Guid.TryParse(principal.FindFirstValue(AdminClaims.SessionId), out sessionId);
    }

    /// <summary>"iPhone · Safari" style description; deliberately coarse.</summary>
    public static string DescribeDevice(string userAgent)
    {
        var ua = userAgent ?? "";
        string device =
            ua.Contains("iPhone", StringComparison.Ordinal) ? "iPhone" :
            ua.Contains("iPad", StringComparison.Ordinal) ? "iPad" :
            ua.Contains("Android", StringComparison.Ordinal) ? "Android phone" :
            ua.Contains("Windows", StringComparison.Ordinal) ? "Windows computer" :
            ua.Contains("Mac OS X", StringComparison.Ordinal) ? "Mac" :
            ua.Contains("Linux", StringComparison.Ordinal) ? "Linux computer" : "Unknown device";
        string browser =
            ua.Contains("Edg/", StringComparison.Ordinal) ? "Edge" :
            ua.Contains("Firefox/", StringComparison.Ordinal) || ua.Contains("FxiOS", StringComparison.Ordinal) ? "Firefox" :
            ua.Contains("Chrome/", StringComparison.Ordinal) || ua.Contains("CriOS", StringComparison.Ordinal) ? "Chrome" :
            ua.Contains("Safari/", StringComparison.Ordinal) ? "Safari" : "browser";
        var text = $"{device} · {browser}";
        return text.Length > AdminLimits.Device ? text[..AdminLimits.Device] : text;
    }

    /// <summary>IPv4 to /24 and IPv6 to /48, so the record identifies a network, not a person.</summary>
    public static string? Truncate(IPAddress? ip)
    {
        if (ip is null) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork) { bytes[3] = 0; return new IPAddress(bytes) + "/24"; }
        for (var i = 6; i < bytes.Length; i++) bytes[i] = 0;
        return new IPAddress(bytes) + "/48";
    }
}

/// <summary>Writes <see cref="AdminAuditEvent"/> rows. Never pass customer contact details or secrets.</summary>
public sealed class AuditLog(MopBossDbContext db, TimeProvider clock, IHttpContextAccessor http)
{
    public async Task WriteAsync(string action, bool succeeded, Guid? actor = null, string? targetType = null,
        string? targetId = null, string? summary = null, bool save = true)
    {
        db.AdminAuditEvents.Add(new AdminAuditEvent
        {
            OccurredAtUtc = clock.GetUtcNow(),
            ActorUserId = actor ?? CurrentUserId(),
            Action = Cap(action, AdminLimits.AuditAction)!,
            TargetType = Cap(targetType, AdminLimits.AuditTarget),
            TargetId = Cap(targetId, AdminLimits.AuditTarget),
            Summary = Cap(summary, AdminLimits.AuditSummary),
            Succeeded = succeeded,
            Network = AdminSessions.Truncate(http.HttpContext?.Connection.RemoteIpAddress),
        });
        if (save) await db.SaveChangesAsync();
    }

    private Guid? CurrentUserId() =>
        Guid.TryParse(http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private static string? Cap(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
