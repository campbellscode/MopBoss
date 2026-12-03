using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace MopBoss.Server.Admin;

/// <summary>
/// How Command Center accounts come into existence (there is no sign-up), run by an operator
/// with server and database access:
///
///   MopBoss.Server provision-admin --role SuperAdmin --email dev@example.com --name "Dev Name"
///   MopBoss.Server provision-admin --role Owner --email linda@example.com --name "Linda Tucker"
///   MopBoss.Server provision-admins            (both, from Admin:Bootstrap:* configuration)
///   MopBoss.Server provision-admin --reset --email someone@example.com   (lost phone + codes)
///   MopBoss.Server provision-owner ...          (the earlier command; same as --role Owner)
///
/// Safe to rerun. For an email that already has an account it never creates a duplicate,
/// never changes its role, password or two-step sign-in: an account that hasn't been
/// activated gets a fresh activation link, an active account is left exactly as it is.
/// Only --reset (explicit, audited) clears a password and two-step sign-in.
///
/// New accounts have NO password: each person opens their own single-use activation link
/// (valid Admin:LinkLifetimeMinutes), chooses a password (hashed by ASP.NET Core Identity)
/// and must enrol an authenticator app before anything else works. Links are emailed;
/// --print-link prints them to this console instead (never logged).
/// </summary>
public static class AdminProvisioning
{
    public const string SingleCommand = "provision-admin";
    public const string BootstrapCommand = "provision-admins";
    public const string OwnerCommand = "provision-owner";

    public static readonly string[] Commands = [SingleCommand, BootstrapCommand, OwnerCommand];

    public sealed record Result(int ExitCode, Guid? UserId, string? Link);

    public static async Task<int> RunAsync(IServiceProvider services, string command, string[] args, TextWriter output)
    {
        string? Arg(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
        var printLink = args.Contains("--print-link");

        if (command == BootstrapCommand)
        {
            var bootstrap = services.GetRequiredService<IConfiguration>().GetSection("Admin:Bootstrap");
            var plan = new[] { (Role: AdminRoles.SuperAdmin, Key: "SuperAdmin"), (Role: AdminRoles.Owner, Key: "Owner") };
            var missing = plan.Where(p => string.IsNullOrWhiteSpace(bootstrap[$"{p.Key}:Email"])).Select(p => $"Admin:Bootstrap:{p.Key}:Email").ToArray();
            if (missing.Length > 0)
            {
                output.WriteLine("Set " + string.Join(" and ", missing) + " (user secrets or environment), then run again. Nothing changed.");
                return 2;
            }
            var worst = 0;
            foreach (var (planRole, key) in plan)
            {
                output.WriteLine($"-- {AdminRoles.Label(planRole)}");
                var r = await ProvisionAsync(services, planRole, bootstrap[$"{key}:Email"]!, bootstrap[$"{key}:Name"], reset: false, printLink, output);
                worst = Math.Max(worst, r.ExitCode);
            }
            return worst;
        }

        var email = Arg("--email");
        var reset = args.Contains("--reset");
        var roleArg = command == OwnerCommand ? AdminRoles.Owner : Arg("--role");
        if (string.IsNullOrWhiteSpace(email) || (!reset && string.IsNullOrWhiteSpace(roleArg)))
        {
            output.WriteLine("Usage: provision-admin --role SuperAdmin|Owner --email <address> [--name \"Full Name\"] [--print-link]");
            output.WriteLine("       provision-admin --reset --email <address> [--print-link]");
            output.WriteLine("       provision-admins [--print-link]   (uses Admin:Bootstrap:SuperAdmin:* and Admin:Bootstrap:Owner:*)");
            return 2;
        }
        var role = AdminRoles.Assignable.FirstOrDefault(r => string.Equals(r, roleArg, StringComparison.OrdinalIgnoreCase));
        if (!reset && role is null)
        {
            output.WriteLine($"Role must be one of: {string.Join(", ", AdminRoles.Assignable)}. Nothing changed.");
            return 2;
        }
        var result = await ProvisionAsync(services, role ?? "", email, Arg("--name"), reset, printLink, output);
        return result.ExitCode;
    }

    public static async Task<Result> ProvisionAsync(
        IServiceProvider services, string role, string email, string? name, bool reset, bool printLink, TextWriter output)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var users = sp.GetRequiredService<UserManager<AdminUser>>();
        var roles = sp.GetRequiredService<RoleManager<AdminRole>>();
        var accounts = sp.GetRequiredService<AdminAccounts>();
        var admin = sp.GetRequiredService<IOptions<AdminOptions>>().Value;
        var audit = sp.GetRequiredService<AuditLog>();
        var clock = sp.GetRequiredService<TimeProvider>();

        if (string.IsNullOrWhiteSpace(admin.PublicOrigin))
        {
            output.WriteLine("Admin:PublicOrigin is not set, so an activation link can't be built. Nothing changed.");
            return new Result(3, null, null);
        }
        email = email.Trim();
        if (!AdminAccounts.LooksLikeEmail(email))
        {
            output.WriteLine("That doesn't look like an email address. Nothing changed.");
            return new Result(2, null, null);
        }
        var user = await users.FindByEmailAsync(email);
        string link;

        if (reset)
        {
            if (user is null)
            {
                output.WriteLine("No account has that email. Nothing changed.");
                return new Result(4, null, null);
            }
            link = await accounts.ResetAccessAsync(user);
            await audit.WriteAsync("admin.access-reset", true, null, "AdminUser", user.Id.ToString(), "Reset by server command");
            output.WriteLine("Access reset: password, authenticator and recovery codes cleared; every device signed out.");
        }
        else
        {
            if (!await roles.RoleExistsAsync(role))
            {
                output.WriteLine($"The {role} role isn't in this database yet. Apply the reviewed migrations first. Nothing changed.");
                return new Result(7, null, null);
            }
            if (user is not null)
            {
                var current = await users.GetRolesAsync(user);
                if (!current.Contains(role))
                {
                    output.WriteLine($"That email already has an account with the role {string.Join(", ", current.DefaultIfEmpty("none"))}. " +
                        "Provisioning never changes an existing account's role; a system administrator can do that in People. Nothing changed.");
                    return new Result(5, user.Id, null);
                }
                if (AdminAccounts.IsDisabled(user))
                {
                    output.WriteLine("That account is disabled. Enable it in People first. Nothing changed.");
                    return new Result(8, user.Id, null);
                }
                if (await users.HasPasswordAsync(user))
                {
                    output.WriteLine($"Already set up as {AdminRoles.Label(role)}. Nothing changed: its password and two-step sign-in are kept.");
                    return new Result(0, user.Id, null);
                }
                link = await accounts.ReissueActivationLinkAsync(user);
                await audit.WriteAsync("admin.invite-resent", true, null, "AdminUser", user.Id.ToString(), "New activation link by server command");
                output.WriteLine("Not activated yet: a new activation link was issued; earlier links no longer work.");
            }
            else
            {
                if (role == AdminRoles.Owner && (await users.GetUsersInRoleAsync(AdminRoles.Owner)).Count > 0)
                {
                    output.WriteLine("An owner account already exists with a different email. Nothing changed. " +
                        "(To recover access, run provision-admin --reset --email <owner email>.)");
                    return new Result(5, null, null);
                }
                user = new AdminUser
                {
                    Id = Guid.NewGuid(),
                    UserName = email,
                    Email = email,
                    DisplayName = AdminAccounts.CleanName(name, AdminRoles.Label(role)),
                    CreatedAtUtc = clock.GetUtcNow(),
                    LockoutEnabled = true,
                };
                var created = await users.CreateAsync(user);
                if (!created.Succeeded)
                {
                    output.WriteLine("The account could not be created: " + string.Join(" ", created.Errors.Select(e => e.Description)));
                    return new Result(6, null, null);
                }
                await users.AddToRoleAsync(user, role);
                await audit.WriteAsync("admin.invited", true, null, "AdminUser", user.Id.ToString(), $"{role} created by server command");
                link = await accounts.ActivationLinkAsync(user);
                output.WriteLine($"Created {AdminRoles.Label(role)} account (no password until they activate it).");
            }
        }

        if (printLink)
        {
            output.WriteLine($"Activation link (works once, for {admin.LinkLifetimeMinutes} minutes). Give it only to the account holder:");
            output.WriteLine(link);
        }
        else
        {
            await accounts.SendActivationAsync(user, link, CancellationToken.None);
            output.WriteLine(accounts.EmailDelivers
                ? $"Activation email sent to the account's address. The link works once, for {admin.LinkLifetimeMinutes} minutes."
                : "Email isn't configured here, so nothing was sent. Run again with --print-link to get the link.");
        }
        return new Result(0, user.Id, link);
    }
}
