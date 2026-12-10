using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MopBoss.Server.Admin;

public enum AccountStatus
{
    /// <summary>Invited: hasn't opened the activation link and chosen a password yet.</summary>
    Invited,
    /// <summary>Password chosen but two-step sign-in not finished.</summary>
    SetupIncomplete,
    Active,
    /// <summary>Paused after repeated wrong passwords (clears on its own, or unlock).</summary>
    Locked,
    /// <summary>Switched off by a system administrator. Can't sign in or use links.</summary>
    Disabled,
}

/// <summary>
/// Account rules shared by the provisioning command and the People screen, so both behave
/// the same: activation links, status, and the "never lose the last system administrator" guard.
/// </summary>
public sealed class AdminAccounts(
    UserManager<AdminUser> users,
    IOptions<AdminOptions> options,
    IAccountEmailSender sender,
    AdminSessions sessions,
    TimeProvider clock)
{
    /// <summary>Identity's own way to switch an account off: a lockout that never ends.</summary>
    public static readonly DateTimeOffset DisabledUntil = DateTimeOffset.MaxValue;

    public static bool IsDisabled(AdminUser user) => user.LockoutEnd is { } end && end >= DisabledUntil.AddYears(-1);

    public async Task<AccountStatus> StatusAsync(AdminUser user)
    {
        if (IsDisabled(user)) return AccountStatus.Disabled;
        if (!await users.HasPasswordAsync(user)) return AccountStatus.Invited;
        if (user.LockoutEnd is { } end && end > clock.GetUtcNow()) return AccountStatus.Locked;
        return user.TwoFactorEnabled ? AccountStatus.Active : AccountStatus.SetupIncomplete;
    }

    /// <summary>System administrators who can still sign in (not disabled, password chosen).</summary>
    public async Task<int> UsableSuperAdminCountAsync(Guid? except = null)
    {
        var count = 0;
        foreach (var u in await users.GetUsersInRoleAsync(AdminRoles.SuperAdmin))
            if (u.Id != except && !IsDisabled(u) && await users.HasPasswordAsync(u)) count++;
        return count;
    }

    /// <summary>True when this change would leave no usable system administrator.</summary>
    public async Task<bool> WouldRemoveLastSuperAdminAsync(AdminUser target) =>
        await users.IsInRoleAsync(target, AdminRoles.SuperAdmin)
        && !IsDisabled(target)
        && await users.HasPasswordAsync(target)
        && await UsableSuperAdminCountAsync(except: target.Id) == 0;

    /// <summary>Whether account emails really leave the server (false: they're only logged, without links).</summary>
    public bool EmailDelivers => sender is not LoggingAccountEmailSender;

    /// <summary>
    /// A single-use activation link for an account that has no password yet. All links are spent
    /// once the account is set up.
    /// </summary>
    public async Task<string> ActivationLinkAsync(AdminUser user)
    {
        var token = await users.GenerateUserTokenAsync(user, TokenOptions.DefaultProvider, AuthController.SetupPurpose);
        return AuthController.BuildLink(options.Value, "setup", user.Id, token);
    }

    /// <summary>
    /// A replacement link for an account that was never activated (the earlier one expired or went
    /// astray). Changing the security stamp first cancels every earlier link, so only the newest works.
    /// Never used for an activated account: its password and two-step sign-in stay as they are.
    /// </summary>
    public async Task<string> ReissueActivationLinkAsync(AdminUser user)
    {
        if (await users.HasPasswordAsync(user)) throw new InvalidOperationException("Only for accounts that were never activated.");
        await users.UpdateSecurityStampAsync(user);
        return await ActivationLinkAsync(user);
    }

    public Task SendActivationAsync(AdminUser user, string link, CancellationToken ct) =>
        sender.SendAsync(new AccountEmail(AccountEmailKind.AccountSetup, user.Email!, user.DisplayName, link), ct);

    /// <summary>
    /// Back to "not set up": no password, no authenticator, no recovery codes, no devices.
    /// For someone who has lost their phone and recovery codes. Returns a new activation link.
    /// </summary>
    public async Task<string> ResetAccessAsync(AdminUser user)
    {
        if (await users.HasPasswordAsync(user)) await users.RemovePasswordAsync(user);
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
        await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 1); // cancels every existing code
        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        await sessions.RevokeAllAsync(user.Id);
        await users.UpdateSecurityStampAsync(user);
        return await ActivationLinkAsync(user);
    }

    public async Task DisableAsync(AdminUser user)
    {
        await users.SetLockoutEnabledAsync(user, true);
        await users.SetLockoutEndDateAsync(user, DisabledUntil);
        await sessions.RevokeAllAsync(user.Id);
        await users.UpdateSecurityStampAsync(user);
    }

    public async Task EnableAsync(AdminUser user)
    {
        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
    }

    public static string CleanName(string? name, string fallback)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0 || n.Any(char.IsControl)) return fallback;
        return n.Length <= AdminLimits.DisplayName ? n : n[..AdminLimits.DisplayName];
    }

    public static bool LooksLikeEmail(string? email) =>
        !string.IsNullOrWhiteSpace(email) && email.Length <= 254 && System.Net.Mail.MailAddress.TryCreate(email.Trim(), out var a)
        && a.Address == email.Trim() && !email.Any(char.IsControl);

    /// <summary>Last time each account was seen on any device (null if never signed in).</summary>
    public static async Task<Dictionary<Guid, (DateTimeOffset? LastSeen, int Active)>> SessionSummaryAsync(
        Data.MopBossDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await db.AdminSessions.AsNoTracking()
            .GroupBy(s => s.UserId)
            .Select(g => new { g.Key, Last = g.Max(s => (DateTimeOffset?)s.LastSeenAtUtc), Active = g.Count(s => s.RevokedAtUtc == null) })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Key, r => (r.Last, r.Active));
    }
}
