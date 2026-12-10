using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MopBoss.Server.Admin;
using MopBoss.Server.Tests.Support;

namespace MopBoss.Server.Tests;

/// <summary>
/// The two permanent roles (SuperAdmin, Owner), repeatable provisioning, and the People section:
/// what each role can reach, and every account action with its guards.
/// </summary>
[Collection(SqlServerCollection.Name)]
public class AdminPeopleTests(SqlServerFixture sql)
{
    private const string DevEmail = "dev@example.test";
    private const string LindaEmail = "linda@example.test";

    private static async Task<JsonElement> Json(HttpResponseMessage res) => await res.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<JsonElement> PersonAsync(AdminClient admin, string email)
    {
        var list = await Json(await admin.GetAsync("/api/admin/people"));
        return list.GetProperty("people").EnumerateArray().Single(p => p.GetProperty("email").GetString() == email);
    }

    private static async Task<HttpResponseMessage> ActAsync(AdminClient admin, string email, string action, object? extra = null)
    {
        var p = await PersonAsync(admin, email);
        var token = p.GetProperty("token").GetString();
        object body = extra is null ? new { token } : new { token, role = extra };
        return await admin.PostAsync($"/api/admin/people/{p.GetProperty("id").GetGuid()}/{action}", body);
    }

    private async Task<(AdminApiFactory Factory, AdminClient Dev, Owner DevAccount, AdminClient Linda, Owner LindaAccount)> BothAsync(
        bool leastPrivilege = false)
    {
        var cs = await sql.NewMigratedDatabaseAsync();
        var factory = new AdminApiFactory(leastPrivilege ? await sql.RuntimeLoginAsync(cs, expectedGrants: 18) : cs);
        var dev = factory.NewDevice();
        var devAccount = await AdminFlows.ProvisionAsync(factory, dev, AdminRoles.SuperAdmin, DevEmail);
        var linda = factory.NewDevice();
        var lindaAccount = await AdminFlows.ProvisionAsync(factory, linda, AdminRoles.Owner, LindaEmail);
        return (factory, dev, devAccount, linda, lindaAccount);
    }

    // ------------------------------------------------------------------ provisioning

    [Fact]
    public async Task Provisioning_is_repeatable_and_never_changes_an_existing_account()
    {
        var (factory, dev, devAccount, _, _) = await BothAsync();
        await using var _f = factory;
        using var users = factory.Services.CreateScope();
        var manager = users.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        var before = await manager.FindByEmailAsync(DevEmail);
        var hash = before!.PasswordHash;
        var codes = await manager.CountRecoveryCodesAsync(before);

        var output = new StringWriter();
        var again = await AdminProvisioning.ProvisionAsync(factory.Services, AdminRoles.SuperAdmin, DevEmail, "Someone Else", false, false, output);
        Assert.Equal((0, (string?)null), (again.ExitCode, again.Link));
        Assert.Contains("Nothing changed", output.ToString());

        var escalate = await AdminProvisioning.ProvisionAsync(factory.Services, AdminRoles.SuperAdmin, LindaEmail, null, false, false, TextWriter.Null);
        Assert.Equal(5, escalate.ExitCode); // Linda's Owner account is never silently made SuperAdmin
        var demote = await AdminProvisioning.ProvisionAsync(factory.Services, AdminRoles.Owner, DevEmail, null, false, false, TextWriter.Null);
        Assert.Equal(5, demote.ExitCode);

        using var check = factory.Services.CreateScope();
        var m = check.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        var after = await m.FindByEmailAsync(DevEmail);
        Assert.Equal(hash, after!.PasswordHash);
        Assert.True(after.TwoFactorEnabled);
        Assert.Equal(codes, await m.CountRecoveryCodesAsync(after));
        Assert.Equal(["SuperAdmin"], await m.GetRolesAsync(after));
        Assert.Equal(["Owner"], await m.GetRolesAsync((await m.FindByEmailAsync(LindaEmail))!));
        Assert.Equal(2, m.Users.Count());
        Assert.Equal(HttpStatusCode.OK, (await dev.GetAsync("/api/admin/people")).StatusCode); // still signed in
    }

    [Fact]
    public async Task An_account_that_isnt_activated_gets_a_fresh_link_instead_of_a_duplicate()
    {
        await using var factory = new AdminApiFactory(await sql.NewMigratedDatabaseAsync());
        var first = await AdminProvisioning.ProvisionAsync(factory.Services, AdminRoles.Owner, LindaEmail, "Linda Tucker", false, true, TextWriter.Null);
        var second = await AdminProvisioning.ProvisionAsync(factory.Services, AdminRoles.Owner, LindaEmail, "Linda Tucker", false, true, TextWriter.Null);
        Assert.Equal(first.UserId, second.UserId);
        Assert.NotNull(second.Link);
        Assert.NotEqual(first.Link, second.Link);
        Assert.Equal(1, factory.Db(db => db.Users.Count()));
    }

    [Fact]
    public async Task Both_accounts_can_be_provisioned_from_configuration_and_rerun_safely()
    {
        await using var baseFactory = new AdminApiFactory(await sql.NewMigratedDatabaseAsync());
        var missing = new StringWriter();
        Assert.Equal(2, await AdminProvisioning.RunAsync(baseFactory.Services, AdminProvisioning.BootstrapCommand, [], missing));
        Assert.Contains("Admin:Bootstrap:SuperAdmin:Email", missing.ToString());

        await using var factory = baseFactory.WithWebHostBuilder(b => b
            .UseSetting("Admin:Bootstrap:SuperAdmin:Email", DevEmail).UseSetting("Admin:Bootstrap:SuperAdmin:Name", "Dev Admin")
            .UseSetting("Admin:Bootstrap:Owner:Email", LindaEmail).UseSetting("Admin:Bootstrap:Owner:Name", "Linda Tucker"));
        Assert.Equal(0, await AdminProvisioning.RunAsync(factory.Services, AdminProvisioning.BootstrapCommand, [], TextWriter.Null));
        Assert.Equal(0, await AdminProvisioning.RunAsync(factory.Services, AdminProvisioning.BootstrapCommand, [], TextWriter.Null));
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        Assert.Equal(2, users.Users.Count());
        Assert.Equal(["SuperAdmin"], await users.GetRolesAsync((await users.FindByEmailAsync(DevEmail))!));
        Assert.Equal(["Owner"], await users.GetRolesAsync((await users.FindByEmailAsync(LindaEmail))!));
        Assert.All(users.Users.ToList(), u => Assert.Null(u.PasswordHash)); // each chooses their own
        // Each person got their own private link.
        var links = baseFactory.Emails.Sent.Where(e => e.Kind == AccountEmailKind.AccountSetup).ToList();
        Assert.Contains(links, e => e.To == DevEmail);
        Assert.Contains(links, e => e.To == LindaEmail);
        Assert.DoesNotContain(links, e => e.To == DevEmail && links.Any(o => o.To == LindaEmail && o.Link == e.Link));
    }

    // ------------------------------------------------------------------ what each role can reach

    [Fact]
    public async Task Linda_runs_the_business_but_cannot_reach_system_administration()
    {
        var (factory, _, _, linda, _) = await BothAsync();
        await using var _f = factory;

        var session = await Json(await linda.GetAsync("/api/admin/auth/session"));
        var perms = session.GetProperty("user").GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToArray();
        Assert.Equivalent(Permissions.Business, perms, strict: true);

        foreach (var url in new[] { "/api/admin/requests", "/api/admin/content", "/api/admin/media", "/api/admin/dashboard", "/api/admin/account" })
            Assert.Equal(HttpStatusCode.OK, (await linda.GetAsync(url)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await linda.GetAsync("/api/admin/people")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await linda.GetAsync("/api/admin/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await linda.PostAsync("/api/admin/people", new { email = "x@example.test", role = "SuperAdmin" })).StatusCode);
        Assert.Equal(0, factory.Db(db => db.Users.Count(u => u.Email == "x@example.test")));
    }

    [Fact]
    public async Task The_system_administrator_sees_everyone_and_the_activity_log()
    {
        var (factory, dev, _, _, _) = await BothAsync();
        await using var _f = factory;
        var list = await Json(await dev.GetAsync("/api/admin/people"));
        var people = list.GetProperty("people").EnumerateArray().ToList();
        Assert.Equal(2, people.Count);
        Assert.All(people, p => Assert.Equal("Active", p.GetProperty("status").GetString()));
        Assert.All(people, p => Assert.True(p.GetProperty("twoStep").GetBoolean()));
        Assert.True(people.Single(p => p.GetProperty("email").GetString() == DevEmail).GetProperty("isYou").GetBoolean());

        var audit = await Json(await dev.GetAsync("/api/admin/audit"));
        Assert.Contains(audit.GetProperty("items").EnumerateArray(), e => e.GetProperty("action").GetString() == "auth.setup");
    }

    // ------------------------------------------------------------------ account actions

    [Fact]
    public async Task Disabling_signs_them_out_and_keeps_them_out_until_enabled()
    {
        var (factory, dev, _, linda, lindaAccount) = await BothAsync();
        await using var _f = factory;

        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, LindaEmail, "disable")).StatusCode);
        Assert.Equal("Disabled", (await PersonAsync(dev, LindaEmail)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await linda.GetAsync("/api/admin/requests")).StatusCode);

        using var other = factory.NewDevice();
        var refused = await other.PostAsync("/api/admin/auth/sign-in", new { email = LindaEmail, password = lindaAccount.Password, remember = false });
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal(AuthController.SignInFailed, (await Json(refused)).GetProperty("detail").GetString()); // nothing revealed

        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, LindaEmail, "enable")).StatusCode);
        await AdminFlows.SignInAsync(other, lindaAccount);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/api/admin/requests")).StatusCode);
    }

    [Fact]
    public async Task Signing_someone_out_everywhere_ends_every_device()
    {
        var (factory, dev, _, linda, _) = await BothAsync();
        await using var _f = factory;
        Assert.Equal(1, (await PersonAsync(dev, LindaEmail)).GetProperty("signedInDevices").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, LindaEmail, "sign-out-everywhere")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await linda.GetAsync("/api/admin/requests")).StatusCode);
        Assert.Equal(0, (await PersonAsync(dev, LindaEmail)).GetProperty("signedInDevices").GetInt32());
    }

    [Fact]
    public async Task Every_people_action_works_with_only_the_least_privilege_grants()
    {
        var (factory, dev, _, _, _) = await BothAsync(leastPrivilege: true);
        await using var _f = factory;
        Assert.Equal(HttpStatusCode.OK,
            (await dev.PostAsync("/api/admin/people", new { email = "helper@example.test", name = "Helper", role = AdminRoles.Owner })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, "helper@example.test", "resend")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, LindaEmail, "role", AdminRoles.SuperAdmin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, LindaEmail, "role", AdminRoles.Owner)).StatusCode);
        Assert.Equal("Owner", (await PersonAsync(dev, LindaEmail)).GetProperty("role").GetString());
        foreach (var action in new[] { "sign-out-everywhere", "disable", "enable", "unlock", "password-reset", "reset-access" })
            Assert.Equal((action, HttpStatusCode.OK), (action, (await ActAsync(dev, LindaEmail, action)).StatusCode));
        Assert.Equal(HttpStatusCode.OK, (await dev.GetAsync("/api/admin/audit?area=admin")).StatusCode);
    }

    [Fact]
    public async Task Changing_a_role_takes_effect_at_their_next_sign_in()
    {
        var (factory, dev, _, linda, lindaAccount) = await BothAsync();
        await using var _f = factory;
        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, LindaEmail, "role", AdminRoles.SuperAdmin)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await linda.GetAsync("/api/admin/requests")).StatusCode);
        await AdminFlows.SignInAsync(linda, lindaAccount);
        Assert.Equal(HttpStatusCode.OK, (await linda.GetAsync("/api/admin/people")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, LindaEmail, "role", AdminRoles.Owner)).StatusCode);
        await AdminFlows.SignInAsync(linda, lindaAccount);
        Assert.Equal(HttpStatusCode.Forbidden, (await linda.GetAsync("/api/admin/people")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ActAsync(dev, LindaEmail, "role", "Root")).StatusCode);
    }

    [Fact]
    public async Task Nobody_can_lock_themselves_out_or_remove_the_last_system_administrator()
    {
        var (factory, dev, _, _, _) = await BothAsync();
        await using var _f = factory;
        foreach (var action in new[] { "disable", "reset-access", "sign-out-everywhere", "role" })
        {
            var res = await ActAsync(dev, DevEmail, action, action == "role" ? AdminRoles.Owner : null);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            Assert.Contains("own account", (await Json(res)).GetProperty("detail").GetString());
        }

        using var scope = factory.Services.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<AdminAccounts>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        var devUser = (await users.FindByEmailAsync(DevEmail))!;
        Assert.True(await accounts.WouldRemoveLastSuperAdminAsync(devUser));

        // An invited (not yet activated) second administrator doesn't count as a usable one...
        var invited = await dev.PostAsync("/api/admin/people", new { email = "second@example.test", name = "Second", role = AdminRoles.SuperAdmin });
        Assert.Equal(HttpStatusCode.OK, invited.StatusCode);
        Assert.True(await accounts.WouldRemoveLastSuperAdminAsync(devUser));
        Assert.False(await accounts.WouldRemoveLastSuperAdminAsync((await users.FindByEmailAsync(LindaEmail))!));
    }

    [Fact]
    public async Task Invitations_can_be_resent_and_resetting_access_requires_setting_up_again()
    {
        var (factory, dev, _, _, lindaAccount) = await BothAsync();
        await using var _f = factory;

        var invite = await dev.PostAsync("/api/admin/people", new { email = "helper@example.test", name = "Helper", role = AdminRoles.SuperAdmin });
        Assert.True((await Json(invite)).GetProperty("emailed").GetBoolean());
        Assert.Equal("Invited", (await PersonAsync(dev, "helper@example.test")).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict,
            (await dev.PostAsync("/api/admin/people", new { email = "helper@example.test", role = AdminRoles.Owner })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, "helper@example.test", "resend")).StatusCode);
        Assert.Equal(2, factory.Emails.Sent.Count(e => e.To == "helper@example.test" && e.Kind == AccountEmailKind.AccountSetup));
        Assert.Equal(HttpStatusCode.BadRequest, (await ActAsync(dev, LindaEmail, "resend")).StatusCode); // already active

        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, LindaEmail, "password-reset")).StatusCode);
        await factory.Emails.WaitForAsync(AccountEmailKind.PasswordReset, to: LindaEmail);

        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, LindaEmail, "reset-access")).StatusCode);
        Assert.Equal("Invited", (await PersonAsync(dev, LindaEmail)).GetProperty("status").GetString());
        using var phone = factory.NewDevice();
        var old = await phone.PostAsync("/api/admin/auth/sign-in", new { email = LindaEmail, password = lindaAccount.Password, remember = false });
        Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        var link = (await factory.Emails.WaitForAsync(AccountEmailKind.AccountSetup, to: LindaEmail)).Link!;
        var (userId, token) = AdminFlows.ParseLink(link);
        Assert.Equal(HttpStatusCode.OK, (await phone.PostAsync("/api/admin/auth/setup", new { userId, token, password = AdminFlows.Password })).StatusCode);
        Assert.Equal("mfa-setup", await phone.StateAsync()); // two-step sign-in must be set up again
    }

    [Fact]
    public async Task Stale_changes_are_refused_and_disabled_accounts_cant_use_links()
    {
        var (factory, dev, _, _, _) = await BothAsync();
        await using var _f = factory;
        var p = await PersonAsync(dev, LindaEmail);
        var id = p.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await dev.PostAsync($"/api/admin/people/{id}/disable", new { token = "stale" })).StatusCode);

        await dev.PostAsync("/api/admin/people", new { email = "temp@example.test", role = AdminRoles.SuperAdmin });
        var link = (await factory.Emails.WaitForAsync(AccountEmailKind.AccountSetup, to: "temp@example.test")).Link!;
        Assert.Equal(HttpStatusCode.OK, (await ActAsync(dev, "temp@example.test", "disable")).StatusCode);
        var (userId, token) = AdminFlows.ParseLink(link);
        using var stranger = factory.NewDevice();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await stranger.PostAsync("/api/admin/auth/setup", new { userId, token, password = AdminFlows.Password })).StatusCode);
    }
}
