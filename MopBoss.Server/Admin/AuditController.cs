using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Data;

namespace MopBoss.Server.Admin;

public record AuditItem(long Id, DateTimeOffset At, string? Who, string Action, string What, string? Target, bool Succeeded, string? Network);
public record AuditPage(AuditItem[] Items, long? Before);

/// <summary>The whole Command Center activity log, newest first (system administrators only).</summary>
[ApiController]
[Route("api/admin/audit")]
[Authorize(Policy = "perm:" + Permissions.AuditView)]
public class AuditController(MopBossDbContext db) : ControllerBase
{
    public const int PageSize = 50;

    [HttpGet]
    public async Task<AuditPage> List([FromQuery] long? before, [FromQuery] string? area, CancellationToken ct)
    {
        var q = db.AdminAuditEvents.AsNoTracking();
        if (before is { } b) q = q.Where(e => e.Id < b);
        if (area is "auth" or "admin" or "content" or "media" or "alert" or "mfa" or "account" or "owner")
            q = q.Where(e => e.Action.StartsWith(area + "."));
        var rows = await q.OrderByDescending(e => e.Id).Take(PageSize).ToListAsync(ct);
        var ids = rows.Select(r => r.ActorUserId).Where(i => i != null).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var targetIds = rows.Where(r => r.TargetType == "AdminUser" && Guid.TryParse(r.TargetId, out _)).Select(r => Guid.Parse(r.TargetId!)).Distinct().ToList();
        var targets = await db.Users.AsNoTracking().Where(u => targetIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return new AuditPage(
            rows.Select(r => new AuditItem(r.Id, r.OccurredAtUtc,
                r.ActorUserId is { } a ? names.GetValueOrDefault(a, "Removed account") : "Server command / not signed in",
                r.Action, Describe(r.Action, r.Succeeded),
                r.TargetType == "AdminUser" && Guid.TryParse(r.TargetId, out var t) ? targets.GetValueOrDefault(t, "an account") : r.TargetId,
                r.Succeeded, r.Network)).ToArray(),
            rows.Count == PageSize ? rows[^1].Id : null);
    }

    public static string Describe(string action, bool ok) => action switch
    {
        "auth.sign-in" => "Sign-in refused",
        "auth.password" => "Password accepted",
        "auth.two-factor" => ok ? "Signed in with authenticator" : "Wrong two-step code",
        "auth.recovery-code" => ok ? "Signed in with a recovery code" : "Wrong recovery code",
        "auth.sign-out" => "Signed out",
        "auth.reset-requested" => ok ? "Password reset requested" : "Password reset requested (no such account)",
        "auth.reset" => ok ? "Password reset" : "Password reset link failed",
        "auth.setup" => ok ? "Account activated" : "Activation link failed",
        "admin.invited" => "Account invited",
        "admin.invite-resent" => "Invitation resent",
        "admin.link-shown" => "Activation link shown (email not configured)",
        "admin.role-changed" => "Role changed",
        "admin.disabled" => "Account disabled",
        "admin.enabled" => "Account enabled",
        "admin.unlocked" => "Account unlocked",
        "admin.sessions-revoked" => "Signed out everywhere (by an administrator)",
        "admin.password-reset-sent" => "Password reset sent (by an administrator)",
        "admin.access-reset" or "owner.access-reset" => "Access reset",
        "owner.provisioned" => "Owner account created",
        _ when action.StartsWith("mfa.") => "Two-step sign-in change",
        _ when action.StartsWith("account.") => "Own account change",
        _ when action.StartsWith("content.") => "Website content " + action[8..],
        _ when action.StartsWith("media.") => "Photo " + action[6..],
        _ when action.StartsWith("request.") || action.StartsWith("alert.") => "Quote request change",
        "application.status" => "Job application status changed",
        "application.deleted" => "Job application deleted",
        _ => action,
    };
}
