using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace MopBoss.Server.Admin;

/// <summary>
/// The only way a Command Center account comes into existence (there is no sign-up), and the
/// documented way to recover the owner's access. Run by an operator on the server:
///
///   MopBoss.Server provision-owner --email linda@example.com --name "Linda Tucker"
///   MopBoss.Server provision-owner --reset --email linda@example.com
///
/// It creates (or resets) the owner with NO password and NO two-step method, and emails a
/// single-use setup link valid for Admin:LinkLifetimeMinutes. --print-link writes the link to
/// this console instead (for a first setup without email); it is never logged.
///
/// Requiring server and database access is what keeps this from being a backdoor: anyone who
/// can run it can already change the database directly. Every run is audited.
/// </summary>
public static class OwnerProvisioning
{
    public const string Command = "provision-owner";

    public sealed record Result(int ExitCode, Guid? UserId, string? Link);

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        string? Arg(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
        var email = Arg("--email");
        if (string.IsNullOrWhiteSpace(email))
        {
            output.WriteLine("Usage: provision-owner --email <address> [--name \"Full Name\"] [--reset] [--print-link]");
            return 2;
        }
        var result = await ProvisionAsync(services, email, Arg("--name"), args.Contains("--reset"), args.Contains("--print-link"), output);
        return result.ExitCode;
    }

    public static async Task<Result> ProvisionAsync(IServiceProvider services, string email, string? name, bool reset, bool printLink, TextWriter output)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var users = sp.GetRequiredService<UserManager<AdminUser>>();
        var admin = sp.GetRequiredService<IOptions<AdminOptions>>().Value;
        var audit = sp.GetRequiredService<AuditLog>();
        var clock = sp.GetRequiredService<TimeProvider>();

        if (string.IsNullOrWhiteSpace(admin.PublicOrigin))
        {
            output.WriteLine("Admin:PublicOrigin is not set, so a setup link can't be built. Nothing changed.");
            return new Result(3, null, null);
        }
        email = email.Trim();
        AdminUser? user;
        if (reset)
        {
            user = await users.FindByEmailAsync(email);
            if (user is null || !await users.IsInRoleAsync(user, AdminRoles.Owner))
            {
                output.WriteLine("No owner account has that email. Nothing changed.");
                return new Result(4, null, null);
            }
            // Back to "not set up": no password, no authenticator, no recovery codes, no devices.
            if (await users.HasPasswordAsync(user)) await users.RemovePasswordAsync(user);
            await users.SetTwoFactorEnabledAsync(user, false);
            await users.ResetAuthenticatorKeyAsync(user);
            await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 1); // cancels every existing code
            await users.SetLockoutEndDateAsync(user, null);
            await users.ResetAccessFailedCountAsync(user);
            await sp.GetRequiredService<AdminSessions>().RevokeAllAsync(user.Id);
            await users.UpdateSecurityStampAsync(user);
            await audit.WriteAsync("owner.access-reset", true, null, "AdminUser", user.Id.ToString(), "Reset by server command");
        }
        else
        {
            if ((await users.GetUsersInRoleAsync(AdminRoles.Owner)).Count > 0)
            {
                output.WriteLine("An owner account already exists. To recover access, run with --reset --email <owner email>. Nothing changed.");
                return new Result(5, null, null);
            }
            user = new AdminUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                Email = email,
                DisplayName = string.IsNullOrWhiteSpace(name) ? "Owner" : name.Trim()[..Math.Min(name.Trim().Length, AdminLimits.DisplayName)],
                CreatedAtUtc = clock.GetUtcNow(),
                LockoutEnabled = true,
            };
            var created = await users.CreateAsync(user);
            if (!created.Succeeded)
            {
                output.WriteLine("The account could not be created: " + string.Join(" ", created.Errors.Select(e => e.Description)));
                return new Result(6, null, null);
            }
            await users.AddToRoleAsync(user, AdminRoles.Owner);
            await audit.WriteAsync("owner.provisioned", true, null, "AdminUser", user.Id.ToString(), "Created by server command");
        }

        var token = await users.GenerateUserTokenAsync(user, TokenOptions.DefaultProvider, AuthController.SetupPurpose);
        var link = AuthController.BuildLink(admin, "setup", user.Id, token);
        if (printLink)
        {
            output.WriteLine($"Setup link (works once, for {admin.LinkLifetimeMinutes} minutes). Give it only to the account holder:");
            output.WriteLine(link);
        }
        else
        {
            await sp.GetRequiredService<IAccountEmailSender>()
                .SendAsync(new AccountEmail(AccountEmailKind.AccountSetup, user.Email!, user.DisplayName, link), CancellationToken.None);
            output.WriteLine($"Setup email sent to the account's address. The link works once, for {admin.LinkLifetimeMinutes} minutes.");
        }
        return new Result(0, user.Id, link);
    }
}
