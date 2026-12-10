using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MopBoss.Server.Data;

namespace MopBoss.Server.Admin;

public record PersonView(Guid Id, string Name, string Email, string Role, string RoleLabel, string Status, bool TwoStep,
    int RecoveryCodesLeft, DateTimeOffset? LockedUntil, DateTimeOffset CreatedAt, DateTimeOffset? LastSeen, int SignedInDevices,
    bool IsYou, string Token);
public record PeopleView(PersonView[] People, bool EmailDelivers, string[] Roles);
public record InviteRequest(string Email, string? Name, string Role);
public record PersonTokenRequest(string Token);
public record RoleRequest(string Role, string Token);
/// <summary>A link is returned only when email can't be sent (development without SMTP).</summary>
public record LinkResult(PersonView Person, bool Emailed, string? Link, string Message);

/// <summary>
/// Accounts for system administrators only (People.Manage): invite, resend, change role,
/// disable/enable, unlock, sign out every device, send a password reset, reset access.
/// You can't change your own role or status here (use Account & security), and the last
/// usable system administrator can't be demoted or disabled. Everything is audited.
/// </summary>
[ApiController]
[Route("api/admin/people")]
[Authorize(Policy = "perm:" + Permissions.PeopleManage)]
public class PeopleController(
    UserManager<AdminUser> users, AdminAccounts accounts, AdminSessions sessions, AuditLog audit,
    AccountEmailQueue emails, MopBossDbContext db, TimeProvider clock, IHostEnvironment env, IOptions<AdminOptions> options)
    : ControllerBase
{
    private const string Changed = "This account was changed somewhere else. Reload and try again.";

    private Guid Me => Guid.Parse(users.GetUserId(User)!);
    private static object Problem(string detail, int status = 400) => new { title = detail, detail, status };

    [HttpGet]
    public async Task<PeopleView> List(CancellationToken ct)
    {
        var all = await users.Users.OrderBy(u => u.CreatedAtUtc).ToListAsync(ct);
        var seen = await AdminAccounts.SessionSummaryAsync(db, clock.GetUtcNow(), ct);
        var people = new List<PersonView>();
        foreach (var u in all) people.Add(await ViewAsync(u, seen));
        return new PeopleView(people.ToArray(), accounts.EmailDelivers, AdminRoles.Assignable);
    }

    [HttpPost]
    public async Task<ActionResult<LinkResult>> Invite(InviteRequest body, CancellationToken ct)
    {
        var email = (body.Email ?? "").Trim();
        if (!AdminAccounts.LooksLikeEmail(email)) return BadRequest(Problem("Enter a valid email address."));
        var role = AdminRoles.Assignable.FirstOrDefault(r => r == body.Role);
        if (role is null) return BadRequest(Problem("Choose a role."));
        if (await users.FindByEmailAsync(email) is not null)
            return Conflict(Problem("That email already has an account. Find it in the list instead.", 409));

        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            LockoutEnabled = true,
            DisplayName = AdminAccounts.CleanName(body.Name, AdminRoles.Label(role)),
            CreatedAtUtc = clock.GetUtcNow(),
        };
        var created = await users.CreateAsync(user);
        if (!created.Succeeded) return BadRequest(Problem("The account couldn't be created."));
        await users.AddToRoleAsync(user, role);
        await audit.WriteAsync("admin.invited", true, Me, "AdminUser", user.Id.ToString(), $"{role} invited");
        return await DeliverAsync(user, "Invitation sent.", ct);
    }

    [HttpPost("{id:guid}/resend")]
    public async Task<ActionResult<LinkResult>> Resend(Guid id, PersonTokenRequest body, CancellationToken ct)
    {
        var (user, error) = await TargetAsync(id, body.Token, allowSelf: false);
        if (user is null) return error!;
        if (await users.HasPasswordAsync(user)) return BadRequest(Problem("This account is already activated. Send a password reset instead."));
        if (AdminAccounts.IsDisabled(user)) return BadRequest(Problem("Enable the account first."));
        await audit.WriteAsync("admin.invite-resent", true, Me, "AdminUser", user.Id.ToString());
        return await DeliverAsync(user, "A new invitation was sent. Earlier links no longer work.", ct, await accounts.ReissueActivationLinkAsync(user));
    }

    [HttpPost("{id:guid}/role")]
    public async Task<ActionResult<PersonView>> ChangeRole(Guid id, RoleRequest body, CancellationToken ct)
    {
        var (user, error) = await TargetAsync(id, body.Token, allowSelf: false);
        if (user is null) return error!;
        var role = AdminRoles.Assignable.FirstOrDefault(r => r == body.Role);
        if (role is null) return BadRequest(Problem("Choose a role."));
        var current = await users.GetRolesAsync(user);
        if (current.SequenceEqual([role])) return await ViewAsync(user);
        if (current.Contains(AdminRoles.SuperAdmin) && role != AdminRoles.SuperAdmin && await accounts.WouldRemoveLastSuperAdminAsync(user))
            return BadRequest(Problem("This is the last system administrator who can sign in. Add another one first."));
        await users.RemoveFromRolesAsync(user, current);
        await users.AddToRoleAsync(user, role);
        await sessions.RevokeAllAsync(user.Id); // new permissions apply from their next sign-in
        await users.UpdateSecurityStampAsync(user);
        await audit.WriteAsync("admin.role-changed", true, Me, "AdminUser", user.Id.ToString(),
            $"{string.Join(",", current.DefaultIfEmpty("none"))} -> {role}; signed out everywhere");
        return await ViewAsync(user);
    }

    [HttpPost("{id:guid}/disable")]
    public async Task<ActionResult<PersonView>> Disable(Guid id, PersonTokenRequest body)
    {
        var (user, error) = await TargetAsync(id, body.Token, allowSelf: false);
        if (user is null) return error!;
        if (await accounts.WouldRemoveLastSuperAdminAsync(user))
            return BadRequest(Problem("This is the last system administrator who can sign in. Add another one first."));
        await accounts.DisableAsync(user);
        await audit.WriteAsync("admin.disabled", true, Me, "AdminUser", user.Id.ToString(), "Disabled; signed out everywhere");
        return await ViewAsync(user);
    }

    [HttpPost("{id:guid}/enable")]
    public async Task<ActionResult<PersonView>> Enable(Guid id, PersonTokenRequest body)
    {
        var (user, error) = await TargetAsync(id, body.Token, allowSelf: false);
        if (user is null) return error!;
        await accounts.EnableAsync(user);
        await audit.WriteAsync("admin.enabled", true, Me, "AdminUser", user.Id.ToString());
        return await ViewAsync(user);
    }

    [HttpPost("{id:guid}/unlock")]
    public async Task<ActionResult<PersonView>> Unlock(Guid id, PersonTokenRequest body)
    {
        var (user, error) = await TargetAsync(id, body.Token, allowSelf: false);
        if (user is null) return error!;
        if (AdminAccounts.IsDisabled(user)) return BadRequest(Problem("This account is disabled. Enable it instead."));
        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        await audit.WriteAsync("admin.unlocked", true, Me, "AdminUser", user.Id.ToString());
        return await ViewAsync(user);
    }

    [HttpPost("{id:guid}/sign-out-everywhere")]
    public async Task<ActionResult<PersonView>> SignOutEverywhere(Guid id, PersonTokenRequest body)
    {
        var (user, error) = await TargetAsync(id, body.Token, allowSelf: false);
        if (user is null) return error!;
        var count = await sessions.RevokeAllAsync(user.Id);
        await users.UpdateSecurityStampAsync(user);
        await audit.WriteAsync("admin.sessions-revoked", true, Me, "AdminUser", user.Id.ToString(), $"{count} device(s)");
        return await ViewAsync(user);
    }

    /// <summary>Emails them a password reset link. Their authenticator app stays as it is.</summary>
    [HttpPost("{id:guid}/password-reset")]
    public async Task<IActionResult> SendPasswordReset(Guid id, PersonTokenRequest body)
    {
        var (user, error) = await TargetAsync(id, body.Token, allowSelf: false);
        if (user is null) return error!;
        if (AdminAccounts.IsDisabled(user) || !await users.HasPasswordAsync(user))
            return BadRequest(Problem("Only activated, enabled accounts can reset a password. Resend the invitation instead."));
        if (!accounts.EmailDelivers)
            return BadRequest(Problem("Email isn't configured here, so a reset link can't be sent. Use \"Reset access\" instead."));
        var token = await users.GeneratePasswordResetTokenAsync(user);
        emails.Enqueue(new AccountEmail(AccountEmailKind.PasswordReset, user.Email!, user.DisplayName,
            AuthController.BuildLink(options.Value, "reset", user.Id, token)));
        await audit.WriteAsync("admin.password-reset-sent", true, Me, "AdminUser", user.Id.ToString());
        return Ok(new { message = "Password reset email sent. They'll still need their authenticator app." });
    }

    /// <summary>For a lost phone AND lost recovery codes: clears password and two-step, sends a new activation link.</summary>
    [HttpPost("{id:guid}/reset-access")]
    public async Task<ActionResult<LinkResult>> ResetAccess(Guid id, PersonTokenRequest body, CancellationToken ct)
    {
        var (user, error) = await TargetAsync(id, body.Token, allowSelf: false);
        if (user is null) return error!;
        if (AdminAccounts.IsDisabled(user)) return BadRequest(Problem("Enable the account first."));
        if (await accounts.WouldRemoveLastSuperAdminAsync(user))
            return BadRequest(Problem("This is the last system administrator who can sign in. Add another one first."));
        var link = await accounts.ResetAccessAsync(user);
        await audit.WriteAsync("admin.access-reset", true, Me, "AdminUser", user.Id.ToString(), "Password and two-step cleared; signed out everywhere");
        return await DeliverAsync(user, "Access reset. A new activation link was sent; they'll choose a password and set up their authenticator again.", ct, link);
    }

    // ------------------------------------------------------------------------------------

    private async Task<(AdminUser? User, ActionResult? Error)> TargetAsync(Guid id, string token, bool allowSelf)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null) return (null, NotFound());
        if (!allowSelf && user.Id == Me)
            return (null, BadRequest(Problem("You can't change your own account here. Use Account & security.")));
        if (user.ConcurrencyStamp != token) return (null, Conflict(Problem(Changed, 409)));
        return (user, null);
    }

    private async Task<ActionResult<LinkResult>> DeliverAsync(AdminUser user, string message, CancellationToken ct, string? link = null)
    {
        link ??= await accounts.ActivationLinkAsync(user);
        if (accounts.EmailDelivers)
        {
            await accounts.SendActivationAsync(user, link, ct);
            return new LinkResult(await ViewAsync(user), true, null, message);
        }
        // Without email (development only: Production refuses to start without SMTP) the
        // administrator is shown the link once, to pass on privately. That is audited.
        if (env.IsProduction()) return StatusCode(503, Problem("Email isn't configured, so the invitation couldn't be sent.", 503));
        await audit.WriteAsync("admin.link-shown", true, Me, "AdminUser", user.Id.ToString(), "Activation link shown (email not configured)");
        return new LinkResult(await ViewAsync(user), false, link,
            "Email isn't configured here, so nothing was sent. Copy this one-time link and give it only to them.");
    }

    private async Task<PersonView> ViewAsync(AdminUser user, Dictionary<Guid, (DateTimeOffset? LastSeen, int Active)>? seen = null)
    {
        seen ??= await AdminAccounts.SessionSummaryAsync(db, clock.GetUtcNow(), HttpContext.RequestAborted);
        var role = (await users.GetRolesAsync(user)).OrderBy(r => Array.IndexOf(AdminRoles.Assignable, r) is var i && i < 0 ? 99 : i).FirstOrDefault() ?? "";
        var status = await accounts.StatusAsync(user);
        var (last, active) = seen.GetValueOrDefault(user.Id);
        return new PersonView(user.Id, user.DisplayName, user.Email ?? "", role, AdminRoles.Label(role),
            status.ToString(), user.TwoFactorEnabled, user.TwoFactorEnabled ? await users.CountRecoveryCodesAsync(user) : 0,
            status == AccountStatus.Locked ? user.LockoutEnd : null, user.CreatedAtUtc, last, active, user.Id == Me,
            user.ConcurrencyStamp ?? "");
    }
}
