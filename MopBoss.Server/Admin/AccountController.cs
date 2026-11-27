using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Data;

namespace MopBoss.Server.Admin;

public record ChangePasswordRequest([Required, MaxLength(512)] string CurrentPassword, [Required, MaxLength(512)] string NewPassword);
public record DeviceSession(Guid Id, string Device, DateTimeOffset SignedInAt, DateTimeOffset LastActiveAt, bool Current);
public record AccountView(string Name, string Email, string[] Roles, bool TwoStepOn, int RecoveryCodesLeft, DeviceSession[] Devices);
public record SecurityEvent(DateTimeOffset At, string What, bool Succeeded);

[ApiController]
[Route("api/admin/account")]
[Authorize(Policy = AdminPolicies.Mfa)]
public class AccountController(
    UserManager<AdminUser> users,
    SignInManager<AdminUser> signIn,
    AdminSessions sessions,
    AuditLog audit,
    AccountEmailQueue emails,
    MopBossDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AccountView>> Get()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        var current = AdminSessions.CurrentSessionId(User);
        var devices = (await sessions.ListActiveAsync(user.Id))
            .Select(s => new DeviceSession(s.Id, s.Device, s.CreatedAtUtc, s.LastSeenAtUtc, s.Id == current)).ToArray();
        return new AccountView(user.DisplayName, user.Email ?? "", (await users.GetRolesAsync(user)).ToArray(),
            user.TwoFactorEnabled, await users.CountRecoveryCodesAsync(user), devices);
    }

    [HttpPost("password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest body)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        var result = await users.ChangePasswordAsync(user, body.CurrentPassword, body.NewPassword);
        if (!result.Succeeded)
        {
            await audit.WriteAsync("account.password", false, user.Id, summary: string.Join(",", result.Errors.Select(e => e.Code)));
            return BadRequest(AuthController.PasswordProblem(result, "That didn't work. Try again."));
        }
        // Every other device is signed out; this one continues with a fresh session.
        var old = AdminSessions.CurrentSessionId(User);
        await sessions.RevokeAllAsync(user.Id);
        await signIn.RefreshSignInAsync(user);
        emails.Enqueue(new AccountEmail(AccountEmailKind.PasswordChanged, user.Email!, user.DisplayName, null));
        await audit.WriteAsync("account.password", true, user.Id, summary: "Password changed; other devices signed out");
        return Ok(new { message = "Password changed. Your other devices were signed out.", previousSession = old });
    }

    [HttpPost("devices/{id:guid}/sign-out")]
    public async Task<IActionResult> SignOutDevice(Guid id)
    {
        var userId = Guid.Parse(users.GetUserId(User)!);
        if (id == AdminSessions.CurrentSessionId(User))
            return BadRequest(AuthController.Problem400("That's this device. Use Sign out instead."));
        var done = await sessions.RevokeAsync(userId, id);
        await audit.WriteAsync("account.device-sign-out", done, userId, "AdminSession", id.ToString());
        return done ? Ok(new { message = "That device has been signed out." }) : NotFound();
    }

    [HttpPost("devices/sign-out-others")]
    public async Task<IActionResult> SignOutOthers()
    {
        var userId = Guid.Parse(users.GetUserId(User)!);
        var count = await sessions.RevokeAllAsync(userId, except: AdminSessions.CurrentSessionId(User));
        await audit.WriteAsync("account.sign-out-others", true, userId, summary: $"{count} device(s) signed out");
        return Ok(new { message = count == 1 ? "1 other device was signed out." : $"{count} other devices were signed out." });
    }

    /// <summary>Signs out every device including this one, and invalidates all existing cookies.</summary>
    [HttpPost("sign-out-everywhere")]
    public async Task<IActionResult> SignOutEverywhere()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        var count = await sessions.RevokeAllAsync(user.Id);
        await users.UpdateSecurityStampAsync(user);
        await signIn.SignOutAsync();
        await audit.WriteAsync("account.sign-out-everywhere", true, user.Id, summary: $"{count} device(s) signed out");
        return Ok(new { message = "You've been signed out everywhere." });
    }

    [HttpGet("activity")]
    public async Task<SecurityEvent[]> Activity()
    {
        var userId = Guid.Parse(users.GetUserId(User)!);
        var rows = await db.AdminAuditEvents.AsNoTracking()
            .Where(e => e.ActorUserId == userId && (e.Action.StartsWith("auth.") || e.Action.StartsWith("mfa.") || e.Action.StartsWith("account.")))
            .OrderByDescending(e => e.Id).Take(20).ToListAsync();
        return rows.Select(r => new SecurityEvent(r.OccurredAtUtc, Describe(r), r.Succeeded)).ToArray();
    }

    private static string Describe(AdminAuditEvent e) => e.Action switch
    {
        "auth.password" => "Password accepted",
        "auth.two-factor" => e.Succeeded ? "Signed in with your authenticator app" : "Wrong two-step code",
        "auth.recovery-code" => e.Succeeded ? "Signed in with a recovery code" : "Wrong recovery code",
        "auth.sign-in" => e.Summary == "Paused after repeated failures" ? "Sign-in paused after repeated wrong passwords" : "Wrong password",
        "auth.sign-out" => "Signed out",
        "auth.reset-requested" => "Password reset requested",
        "auth.reset" => e.Succeeded ? "Password reset" : "Password reset link didn't work",
        "auth.setup" => "Account set up",
        "mfa.enabled" => "Two-step sign-in turned on",
        "mfa.replace" => e.Succeeded ? "Started setting up a new authenticator app" : "Wrong password when changing authenticator app",
        "mfa.replaced" => "New authenticator app confirmed",
        "mfa.recovery-codes" => "New recovery codes made",
        "account.password" => e.Succeeded ? "Password changed" : "Password change didn't work",
        "account.device-sign-out" => "Signed out a device",
        "account.sign-out-others" => "Signed out other devices",
        "account.sign-out-everywhere" => "Signed out everywhere",
        _ => e.Action,
    };
}
