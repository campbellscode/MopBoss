using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MopBoss.Server.Admin;
using MopBoss.Server.Tests.Support;

namespace MopBoss.Server.Tests;

/// <summary>
/// Command Center sign-in, end to end through the real middleware (cookies, antiforgery,
/// Identity, sessions) on a disposable SQL Server database.
/// </summary>
[Collection(SqlServerCollection.Name)]
public class AdminAuthTests(SqlServerFixture sql)
{
    private async Task<AdminApiFactory> FactoryAsync() => new(await sql.NewMigratedDatabaseAsync());

    // Public by design: the sign-in flow itself and the CSRF token.
    private static readonly HashSet<string> Anonymous =
    [
        "GET api/admin/antiforgery", "GET api/admin/auth/session", "POST api/admin/auth/sign-in", "POST api/admin/auth/two-factor",
        "POST api/admin/auth/recovery-code", "POST api/admin/auth/forgot", "POST api/admin/auth/reset", "POST api/admin/auth/setup",
        "POST api/admin/auth/sign-out",
    ];

    [Fact]
    public async Task Every_admin_endpoint_requires_sign_in_and_two_step_unless_it_is_part_of_signing_in()
    {
        await using var factory = await FactoryAsync();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.TrimStart('/').StartsWith("api/admin", StringComparison.Ordinal) == true)
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(m => (Method: m, Endpoint: e)))
            .ToList();
        Assert.NotEmpty(endpoints);

        using var anon = factory.NewDevice();
        foreach (var (method, endpoint) in endpoints)
        {
            var route = endpoint.RoutePattern.RawText!.TrimStart('/');
            var key = $"{method} {route}";
            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).ToList();
            var allowsAnonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            if (Anonymous.Contains(key)) { Assert.True(allowsAnonymous, $"{key} should be explicitly anonymous"); continue; }
            Assert.False(allowsAnonymous, $"{key} must not allow anonymous access");
            Assert.NotEmpty(policies);
            if (key != "GET api/admin/auth/mfa" && key != "POST api/admin/auth/mfa/confirm")
                Assert.All(policies, p => Assert.True(p == AdminPolicies.Mfa || p!.StartsWith("perm:"), $"{key} policy {p} must require two-step sign-in"));

            var url = "/" + System.Text.RegularExpressions.Regex.Replace(route, @"\{[^}]+\}",
                m => m.Value.Contains(":int", StringComparison.Ordinal) ? "1" : Guid.NewGuid().ToString());
            var res = method == "GET" ? await anon.GetAsync(url) : await anon.SendAsync(new HttpMethod(method), url, new { });
            Assert.True(res.StatusCode == HttpStatusCode.Unauthorized, $"{key} answered {(int)res.StatusCode} to an anonymous caller");
        }
    }

    [Fact]
    public async Task Owner_setup_needs_the_emailed_link_a_password_and_an_authenticator_app()
    {
        await using var factory = await FactoryAsync();
        using var device = factory.NewDevice();
        var owner = await AdminFlows.ProvisionOwnerAsync(factory, device);

        Assert.Equal("signed-in", await device.StateAsync());
        Assert.Equal(10, owner.RecoveryCodes.Length);
        var account = await device.JsonAsync(await device.GetAsync("/api/admin/account"));
        Assert.True(account.GetProperty("twoStepOn").GetBoolean());
        Assert.Contains("Owner", account.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));

        // The setup link is single use.
        var mail = await factory.Emails.WaitForAsync(AccountEmailKind.AccountSetup);
        var (userId, token) = AdminFlows.ParseLink(mail.Link!);
        Assert.Contains("#u=", mail.Link); // token in the fragment: never sent to servers or proxies
        using var other = factory.NewDevice();
        var again = await other.PostAsync("/api/admin/auth/setup", new { userId, token, password = "another long password" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal(AuthController.LinkInvalid, (await other.JsonAsync(again)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_password_alone_never_reaches_admin_data()
    {
        await using var factory = await FactoryAsync();
        await AdminProvisioning.ProvisionAsync(factory.Services, AdminRoles.Owner, "owner@example.test", "Linda", false, false, TextWriter.Null);
        var (userId, token) = AdminFlows.ParseLink((await factory.Emails.WaitForAsync(AccountEmailKind.AccountSetup)).Link!);
        using var device = factory.NewDevice();
        await device.PostAsync("/api/admin/auth/setup", new { userId, token, password = AdminFlows.Password });

        Assert.Equal("mfa-setup", await device.StateAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await device.GetAsync("/api/admin/account")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await device.PostAsync("/api/admin/account/devices/sign-out-others")).StatusCode);
    }

    [Fact]
    public async Task An_unfinished_two_step_setup_never_reuses_a_key_that_was_shown_and_offers_a_local_qr_code()
    {
        await using var factory = await FactoryAsync();
        await AdminProvisioning.ProvisionAsync(factory.Services, AdminRoles.Owner, "owner@example.test", "Linda", false, false, TextWriter.Null);
        var (userId, token) = AdminFlows.ParseLink((await factory.Emails.WaitForAsync(AccountEmailKind.AccountSetup)).Link!);
        using var device = factory.NewDevice();
        await device.PostAsync("/api/admin/auth/setup", new { userId, token, password = AdminFlows.Password });

        var first = await device.JsonAsync(await device.GetAsync("/api/admin/auth/mfa"));
        var shown = first.GetProperty("sharedKey").GetString()!;
        // Showing it again changes nothing (a reload mid-setup keeps the same key).
        Assert.Equal(shown, (await device.JsonAsync(await device.GetAsync("/api/admin/auth/mfa"))).GetProperty("sharedKey").GetString());
        // The QR code is drawn by the API itself: a PNG data URI, no external service.
        var qr = first.GetProperty("qrCode").GetString()!;
        Assert.StartsWith("data:image/png;base64,", qr);
        var png = Convert.FromBase64String(qr["data:image/png;base64,".Length..]);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);

        // Abandoned: a wrong password changes nothing; signing in again starts a new setup with a new key.
        using var later = factory.NewDevice();
        Assert.Equal(HttpStatusCode.Unauthorized, (await later.PostAsync("/api/admin/auth/sign-in", new { email = "owner@example.test", password = "not the password", remember = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await later.PostAsync("/api/admin/auth/sign-in", new { email = "owner@example.test", password = AdminFlows.Password, remember = false })).StatusCode);
        Assert.Equal("mfa-setup", await later.StateAsync());
        var fresh = (await later.JsonAsync(await later.GetAsync("/api/admin/auth/mfa"))).GetProperty("sharedKey").GetString()!;
        Assert.NotEqual(shown, fresh);

        // A code from the old (exposed) key no longer turns two-step sign-in on.
        var oldCode = Totp.Code(shown.Replace(" ", "").ToUpperInvariant());
        Assert.Equal(HttpStatusCode.BadRequest, (await later.PostAsync("/api/admin/auth/mfa/confirm", new { code = oldCode })).StatusCode);
    }

    [Fact]
    public async Task Reissuing_an_activation_link_replaces_the_old_one_and_never_touches_an_activated_account()
    {
        await using var factory = await FactoryAsync();
        const string email = "owner@example.test";
        Task<AdminProvisioning.Result> Provision(TextWriter output) =>
            AdminProvisioning.ProvisionAsync(factory.Services, AdminRoles.Owner, email, "Linda", false, false, output);

        await Provision(TextWriter.Null);
        var first = AdminFlows.ParseLink((await factory.Emails.WaitForAsync(AccountEmailKind.AccountSetup)).Link!);
        var output = new StringWriter();
        var again = await Provision(output);
        Assert.Equal(0, again.ExitCode);
        Assert.Contains("earlier links no longer work", output.ToString());
        var second = AdminFlows.ParseLink(factory.Emails.Sent.Last(m => m.Kind == AccountEmailKind.AccountSetup).Link!);
        Assert.Equal(first.UserId, second.UserId); // same account, no duplicate

        using var device = factory.NewDevice();
        var old = await device.PostAsync("/api/admin/auth/setup", new { userId = first.UserId, token = first.Token, password = AdminFlows.Password });
        Assert.Equal(HttpStatusCode.BadRequest, old.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await device.PostAsync("/api/admin/auth/setup", new { userId = second.UserId, token = second.Token, password = AdminFlows.Password })).StatusCode);

        // Activated: provisioning again changes nothing and issues no link.
        var sentBefore = factory.Emails.Sent.Count;
        output = new StringWriter();
        var kept = await Provision(output);
        Assert.Equal(0, kept.ExitCode);
        Assert.Null(kept.Link);
        Assert.Contains("Nothing changed", output.ToString());
        Assert.Equal(sentBefore, factory.Emails.Sent.Count);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        Assert.Single(users.Users.Where(u => u.Email == email));
        Assert.True(await users.CheckPasswordAsync((await users.FindByEmailAsync(email))!, AdminFlows.Password));
    }

    [Fact]
    public async Task Sign_in_errors_do_not_reveal_whether_an_account_exists_and_lockout_looks_the_same()
    {
        await using var factory = await FactoryAsync();
        using (var setup = factory.NewDevice()) await AdminFlows.ProvisionOwnerAsync(factory, setup);
        using var device = factory.NewDevice();

        async Task<(HttpStatusCode, string)> Try(string email, string password)
        {
            var res = await device.PostAsync("/api/admin/auth/sign-in", new { email, password, remember = false });
            return (res.StatusCode, (await device.JsonAsync(res)).GetProperty("detail").GetString()!);
        }
        var unknown = await Try("nobody@example.test", "whatever password");
        var wrong = await Try("owner@example.test", "wrong password!!");
        Assert.Equal(unknown, wrong);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.Item1);
        Assert.Equal(AuthController.SignInFailed, wrong.Item2);

        for (var i = 0; i < 4; i++) await Try("owner@example.test", "wrong password!!");
        // Now paused: even the right password gets the same generic answer.
        Assert.Equal(unknown, await Try("owner@example.test", AdminFlows.Password));
        Assert.True(factory.Db(db => db.Users.Single().LockoutEnd) > DateTimeOffset.UtcNow);

        // The audit trail records attempts without the typed email or password.
        var summaries = factory.Db(db => db.AdminAuditEvents.Select(e => e.Summary ?? "").ToList());
        Assert.DoesNotContain(summaries, s => s.Contains("nobody@") || s.Contains("wrong password"));
        Assert.Contains(summaries, s => s == "No matching account");
    }

    [Fact]
    public async Task Two_step_codes_and_single_use_recovery_codes()
    {
        await using var factory = await FactoryAsync();
        Owner owner;
        using (var setup = factory.NewDevice()) owner = await AdminFlows.ProvisionOwnerAsync(factory, setup);

        using var device = factory.NewDevice();
        await device.PostAsync("/api/admin/auth/sign-in", new { email = owner.Email, password = owner.Password, remember = false });
        Assert.Equal("code-required", await device.StateAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync("/api/admin/account")).StatusCode);
        var bad = await device.PostAsync("/api/admin/auth/two-factor", new { code = "000000" });
        Assert.Equal(AuthController.CodeFailed, (await device.JsonAsync(bad)).GetProperty("detail").GetString());

        var recovery = await device.PostAsync("/api/admin/auth/recovery-code", new { code = owner.RecoveryCodes[0] });
        Assert.Equal(HttpStatusCode.OK, recovery.StatusCode);
        Assert.Equal(9, (await device.JsonAsync(await device.GetAsync("/api/admin/account"))).GetProperty("recoveryCodesLeft").GetInt32());

        using var second = factory.NewDevice();
        await second.PostAsync("/api/admin/auth/sign-in", new { email = owner.Email, password = owner.Password, remember = false });
        var reuse = await second.PostAsync("/api/admin/auth/recovery-code", new { code = owner.RecoveryCodes[0] });
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
    }

    [Fact]
    public async Task Password_reset_is_generic_single_use_signs_out_devices_and_still_needs_two_step()
    {
        await using var factory = await FactoryAsync();
        using var device = factory.NewDevice();
        var owner = await AdminFlows.ProvisionOwnerAsync(factory, device);

        using var stranger = factory.NewDevice();
        var a = await stranger.PostAsync("/api/admin/auth/forgot", new { email = "nobody@example.test" });
        var b = await stranger.PostAsync("/api/admin/auth/forgot", new { email = owner.Email });
        Assert.Equal(HttpStatusCode.Accepted, a.StatusCode);
        Assert.Equal(await a.Content.ReadAsStringAsync(), await b.Content.ReadAsStringAsync());

        var mail = await factory.Emails.WaitForAsync(AccountEmailKind.PasswordReset);
        Assert.Equal(owner.Email, mail.To);
        var (userId, token) = AdminFlows.ParseLink(mail.Link!);
        var reset = await stranger.PostAsync("/api/admin/auth/reset", new { userId, token, password = "a brand new long password" });
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal("signed-out", await stranger.StateAsync()); // a reset never signs anyone in

        Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync("/api/admin/account")).StatusCode); // devices signed out
        var reuse = await stranger.PostAsync("/api/admin/auth/reset", new { userId, token, password = "yet another long password" });
        Assert.Equal(HttpStatusCode.BadRequest, reuse.StatusCode);

        var signIn = await stranger.PostAsync("/api/admin/auth/sign-in", new { email = owner.Email, password = "a brand new long password", remember = false });
        Assert.Equal("code-required", (await stranger.JsonAsync(signIn)).GetProperty("state").GetString());
        await factory.Emails.WaitForAsync(AccountEmailKind.PasswordChanged);
    }

    [Fact]
    public async Task One_device_can_be_signed_out_and_everyone_can_be_signed_out()
    {
        await using var factory = await FactoryAsync();
        using var phone = factory.NewDevice();
        var owner = await AdminFlows.ProvisionOwnerAsync(factory, phone);
        using var laptop = factory.NewDevice();
        await AdminFlows.SignInAsync(laptop, owner);

        var devices = (await phone.JsonAsync(await phone.GetAsync("/api/admin/account"))).GetProperty("devices").EnumerateArray().ToList();
        Assert.Equal(2, devices.Count);
        var laptopId = devices.Single(d => !d.GetProperty("current").GetBoolean()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await phone.PostAsync($"/api/admin/account/devices/{laptopId}/sign-out")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await laptop.GetAsync("/api/admin/account")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/admin/account")).StatusCode);

        await AdminFlows.SignInAsync(laptop, owner);
        Assert.Equal(HttpStatusCode.OK, (await laptop.PostAsync("/api/admin/account/sign-out-everywhere")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/admin/account")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await laptop.GetAsync("/api/admin/account")).StatusCode);
    }

    [Fact]
    public async Task Sessions_end_after_the_absolute_limit_even_while_active()
    {
        await using var factory = await FactoryAsync();
        using var device = factory.NewDevice();
        await AdminFlows.ProvisionOwnerAsync(factory, device);
        Assert.Equal(HttpStatusCode.OK, (await device.GetAsync("/api/admin/account")).StatusCode);

        factory.Db(db => db.AdminSessions.ExecuteUpdate(u => u.SetProperty(s => s.CreatedAtUtc, DateTimeOffset.UtcNow.AddHours(-13))));
        Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync("/api/admin/account")).StatusCode);
        Assert.True(factory.Db(db => db.AdminSessions.All(s => s.RevokedAtUtc != null)));
    }

    [Fact]
    public async Task Changes_without_a_valid_antiforgery_token_are_refused()
    {
        await using var factory = await FactoryAsync();
        using var device = factory.NewDevice();
        await AdminFlows.ProvisionOwnerAsync(factory, device);

        var missing = await device.PostAsync("/api/admin/account/devices/sign-out-others", withToken: false);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("csrf", (await device.JsonAsync(missing)).GetProperty("code").GetString());

        // A token from another browser (e.g. an attacker's own session) is not accepted either.
        using var attacker = factory.NewDevice();
        var foreign = new HttpRequestMessage(HttpMethod.Post, "/api/admin/account/devices/sign-out-others") { Content = JsonContent.Create(new { }) };
        foreign.Headers.Add(AdminSetup.AntiforgeryHeader, await attacker.TokenAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await device.Http.SendAsync(foreign)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await device.PostAsync("/api/admin/account/devices/sign-out-others")).StatusCode);
    }

    [Fact]
    public async Task Cookies_are_host_only_secure_http_only_strict_and_responses_are_private()
    {
        await using var factory = await FactoryAsync();
        using var device = factory.NewDevice();
        var owner = await AdminFlows.ProvisionOwnerAsync(factory, device);
        await device.PostAsync("/api/admin/auth/sign-out");
        await device.PostAsync("/api/admin/auth/sign-in", new { email = owner.Email, password = owner.Password, remember = false });
        var res = await device.PostAsync("/api/admin/auth/two-factor", new { code = Totp.Code(owner.AuthenticatorKey) });

        var cookie = res.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-mb-admin="));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);

        var session = await device.GetAsync("/api/admin/account");
        Assert.Contains("no-store", session.Headers.CacheControl!.ToString());
        Assert.Equal("noindex, nofollow", session.Headers.GetValues("X-Robots-Tag").Single());
        Assert.True(factory.Db(db => db.DataProtectionKeys.Any())); // key ring persisted in the database
    }

    [Fact]
    public async Task There_is_one_owner_and_recovery_needs_the_server_command()
    {
        await using var factory = await FactoryAsync();
        using var device = factory.NewDevice();
        var owner = await AdminFlows.ProvisionOwnerAsync(factory, device);

        var second = await AdminProvisioning.ProvisionAsync(factory.Services, AdminRoles.Owner, "someone@example.test", null, false, false, TextWriter.Null);
        Assert.Equal(5, second.ExitCode);
        Assert.Equal(1, factory.Db(db => db.Users.Count()));

        var reset = await AdminProvisioning.ProvisionAsync(factory.Services, AdminRoles.Owner, owner.Email, null, reset: true, printLink: true, TextWriter.Null);
        Assert.Equal(0, reset.ExitCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync("/api/admin/account")).StatusCode);
        var user = factory.Db(db => db.Users.Single());
        Assert.False(user.TwoFactorEnabled);
        Assert.Null(user.PasswordHash);
        Assert.Contains(factory.Db(db => db.AdminAuditEvents.Select(e => e.Action).ToList()), a => a == "admin.access-reset");

        // The old password and recovery codes no longer work; the new link does.
        using var fresh = factory.NewDevice();
        var old = await fresh.PostAsync("/api/admin/auth/sign-in", new { email = owner.Email, password = owner.Password, remember = false });
        Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        var (userId, token) = AdminFlows.ParseLink(reset.Link!);
        Assert.Equal(HttpStatusCode.OK, (await fresh.PostAsync("/api/admin/auth/setup", new { userId, token, password = "a fresh long password" })).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_needs_the_current_one_and_signs_out_other_devices()
    {
        await using var factory = await FactoryAsync();
        using var phone = factory.NewDevice();
        var owner = await AdminFlows.ProvisionOwnerAsync(factory, phone);
        using var laptop = factory.NewDevice();
        await AdminFlows.SignInAsync(laptop, owner);

        var wrong = await phone.PostAsync("/api/admin/account/password", new { currentPassword = "not it at all", newPassword = "a different long password" });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        var shortPw = await phone.PostAsync("/api/admin/account/password", new { currentPassword = owner.Password, newPassword = "short" });
        Assert.Contains("12 characters", (await phone.JsonAsync(shortPw)).GetProperty("detail").GetString());

        var ok = await phone.PostAsync("/api/admin/account/password", new { currentPassword = owner.Password, newPassword = "a different long password" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/admin/account")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await laptop.GetAsync("/api/admin/account")).StatusCode);
    }

    [Fact]
    public async Task A_new_phone_needs_the_password_and_the_old_app_stops_working()
    {
        await using var factory = await FactoryAsync();
        using var device = factory.NewDevice();
        var owner = await AdminFlows.ProvisionOwnerAsync(factory, device);

        Assert.Equal(HttpStatusCode.BadRequest, (await device.PostAsync("/api/admin/auth/mfa/replace", new { password = "wrong one entirely" })).StatusCode);
        var replaced = await device.PostAsync("/api/admin/auth/mfa/replace", new { password = owner.Password });
        var newKey = (await device.JsonAsync(replaced)).GetProperty("sharedKey").GetString()!;
        Assert.NotEqual(owner.AuthenticatorKey, newKey);
        Assert.Equal(HttpStatusCode.OK, (await device.GetAsync("/api/admin/account")).StatusCode); // still signed in
        Assert.Equal(HttpStatusCode.OK, (await device.PostAsync("/api/admin/auth/mfa/confirm", new { code = Totp.Code(newKey) })).StatusCode);

        using var other = factory.NewDevice();
        await other.PostAsync("/api/admin/auth/sign-in", new { email = owner.Email, password = owner.Password, remember = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.PostAsync("/api/admin/auth/two-factor", new { code = Totp.Code(owner.AuthenticatorKey) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.PostAsync("/api/admin/auth/two-factor", new { code = Totp.Code(newKey) })).StatusCode);
    }

    [Fact]
    public async Task The_whole_sign_in_lifecycle_works_with_only_the_least_privilege_grants()
    {
        var cs = await sql.NewMigratedDatabaseAsync();
        var runtime = await sql.RuntimeLoginAsync(cs, expectedGrants: 18);
        await using var factory = new AdminApiFactory(runtime);
        using var phone = factory.NewDevice();
        var owner = await AdminFlows.ProvisionOwnerAsync(factory, phone);
        using var laptop = factory.NewDevice();
        await AdminFlows.SignInAsync(laptop, owner);
        Assert.Equal(HttpStatusCode.OK, (await phone.PostAsync("/api/admin/account/devices/sign-out-others")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.PostAsync("/api/admin/auth/mfa/recovery-codes", new { password = owner.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.PostAsync("/api/admin/account/password", new { currentPassword = owner.Password, newPassword = "another long password here" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/admin/account/activity")).StatusCode);
        var reset = await AdminProvisioning.ProvisionAsync(factory.Services, AdminRoles.Owner, owner.Email, null, reset: true, printLink: true, TextWriter.Null);
        Assert.Equal(0, reset.ExitCode);
    }

    [Fact]
    public async Task Security_activity_is_listed_for_the_owner_in_plain_words()
    {
        await using var factory = await FactoryAsync();
        using var device = factory.NewDevice();
        await AdminFlows.ProvisionOwnerAsync(factory, device);
        var events = await device.Http.GetFromJsonAsync<SecurityEvent[]>("/api/admin/account/activity");
        Assert.Contains(events!, e => e.What == "Two-step sign-in turned on");
        Assert.Contains(events!, e => e.What == "Account set up");
    }
}
