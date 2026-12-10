using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using MopBoss.Server.Configuration;

namespace MopBoss.Server.Tests;

public class StartupValidationTests
{
    private const string Server = "Server=tcp:sql.example.test,1433;User ID=app;Password=x;";

    [Theory]
    [InlineData("Development", "MB-Dev", true)]
    [InlineData("Development", "MB-Prod", false)]
    [InlineData("Production", "MB-Prod", true)]
    [InlineData("Production", "MB-Dev", false)]
    [InlineData("Testing", "MB-Dev", false)]
    [InlineData("Testing", "MB-Prod", false)]
    [InlineData("Staging", "MB-Prod", false)]
    [InlineData("HostedDevelopment", "MB-Dev", true)]
    [InlineData("HostedDevelopment", "MB-Prod", false)]
    [InlineData("HostedDevelopment", "MopBossTest_123", false)]
    [InlineData("Testing", "MopBossTest_123", true)]
    public void Each_environment_may_only_target_its_own_database(string environment, string database, bool ok)
    {
        var cs = $"{Server}Database={database};Encrypt=True;TrustServerCertificate=False";
        var (target, errors) = StartupValidation.ValidateDatabase(environment, cs);
        Assert.Equal(ok, errors.Count == 0);
        Assert.Equal(ok, target is not null);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void A_missing_connection_string_never_falls_back(string environment)
    {
        var (_, errors) = StartupValidation.ValidateDatabase(environment, "");
        Assert.Contains(errors, e => e.Contains("no fallback"));
        Assert.DoesNotContain(errors, e => e.Contains("Found"));
    }

    [Fact]
    public void A_missing_connection_string_names_other_keys_but_never_uses_them()
    {
        var (target, errors) = StartupValidation.ValidateDatabase(
            "Development", null, ["DefaultConnection", "Legacy"]);
        Assert.Null(target); // still no fallback
        var error = Assert.Single(errors);
        Assert.Contains("Found ConnectionStrings:DefaultConnection, ConnectionStrings:Legacy instead", error);
        Assert.Contains("rename that key", error);
    }

    [Theory]
    [InlineData("Encrypt=False;TrustServerCertificate=False", "encrypted")]
    [InlineData("Encrypt=True;TrustServerCertificate=True", "certificate")]
    public void Production_requires_an_encrypted_verified_connection(string options, string expected)
    {
        var (_, errors) = StartupValidation.ValidateDatabase("Production", $"{Server}Database=MB-Prod;{options}");
        Assert.Contains(errors, e => e.Contains(expected));
    }

    [Theory]
    [InlineData(@"localhost\SQLEXPRESS")]
    [InlineData(@".\SQLEXPRESS")]
    [InlineData("127.0.0.1,1433")]
    [InlineData(@"tcp:localhost\SQLEXPRESS,1433")]
    [InlineData(@"(local)")]
    public void Production_may_trust_the_certificate_only_of_a_SQL_Server_on_this_machine(string dataSource)
    {
        var local = $"Server={dataSource};User ID=app;Password=x;Database=MB-Prod;Encrypt=True;TrustServerCertificate=True";
        Assert.Empty(StartupValidation.ValidateDatabase("Production", local).Errors);

        // Still encrypted, and still MB-Prod only.
        Assert.Contains(StartupValidation.ValidateDatabase("Production", local.Replace("Encrypt=True", "Encrypt=False")).Errors,
            e => e.Contains("encrypted"));
        Assert.Contains(StartupValidation.ValidateDatabase("Production", local.Replace("MB-Prod", "MB-Dev")).Errors,
            e => e.Contains("must use MB-Prod"));
    }

    [Theory]
    [InlineData("sql.example.test,1433")]
    [InlineData(@"203.0.113.7\SQLEXPRESS")]
    [InlineData("tcp:203.0.113.7,1433")]
    [InlineData(@"np:\\fileserver\pipe\sql\query")]
    public void Production_must_validate_the_certificate_of_any_other_SQL_Server(string dataSource)
    {
        var remote = $"Server={dataSource};User ID=app;Password=x;Database=MB-Prod;Encrypt=True;TrustServerCertificate=True";
        Assert.Contains(StartupValidation.ValidateDatabase("Production", remote).Errors, e => e.Contains("certificate"));
    }

    [Theory]
    [InlineData("localhost", true)]
    [InlineData(@"localhost\SQLEXPRESS", true)]
    [InlineData("127.0.0.1,1433", true)]
    [InlineData("[::1],1433", true)]
    [InlineData(".", true)]
    [InlineData(@"(localdb)\MSSQLLocalDB", true)]
    [InlineData(@"lpc:SERVER\SQLEXPRESS", true)]
    [InlineData(@"np:\\.\pipe\sql\query", true)]
    [InlineData("", false)]
    [InlineData("sql.example.test", false)]
    [InlineData("10.0.0.5,1433", false)]
    [InlineData("localhost.example.test", false)]
    public void Same_machine_detection(string dataSource, bool expected) =>
        Assert.Equal(expected, SqlLocality.IsSameMachine(dataSource));

    [Fact]
    public void Error_messages_never_contain_the_connection_string()
    {
        var (_, errors) = StartupValidation.ValidateDatabase("Development", $"{Server}Database=MB-Prod;Password=TopSecret1");
        Assert.All(errors, e => Assert.DoesNotContain("TopSecret1", e));
        Assert.All(errors, e => Assert.DoesNotContain("sql.example.test", e));
    }

    private static SmtpOptions Smtp(string host, string? overrideTo = null, SmtpSecurity security = SmtpSecurity.StartTls) => new()
    {
        Host = host,
        From = "quotes@example.test",
        To = "linda@example.test",
        DevelopmentRecipientOverride = overrideTo,
        Security = security,
    };

    [Fact]
    public void Production_must_have_smtp_and_tls()
    {
        Assert.NotEmpty(StartupValidation.ValidateSmtp("Production", new SmtpOptions()));
        Assert.NotEmpty(StartupValidation.ValidateSmtp("Production", Smtp("smtp.example.test", security: SmtpSecurity.None)));
        Assert.NotEmpty(StartupValidation.ValidateSmtp("Production", Smtp("smtp.example.test", overrideTo: "t@example.test")));
        Assert.Empty(StartupValidation.ValidateSmtp("Production", Smtp("smtp.example.test")));
    }

    [Fact]
    public void Outside_production_a_real_relay_needs_a_test_inbox()
    {
        Assert.Empty(StartupValidation.ValidateSmtp("Development", new SmtpOptions())); // logs only
        Assert.Empty(StartupValidation.ValidateSmtp("Development", Smtp("localhost"))); // capture service
        Assert.Empty(StartupValidation.ValidateSmtp("Development", Smtp("127.0.0.1")));
        Assert.NotEmpty(StartupValidation.ValidateSmtp("Development", Smtp("smtp.example.test")));
        Assert.Empty(StartupValidation.ValidateSmtp("Development", Smtp("smtp.example.test", "inbox@example.test")));
    }

    [Fact]
    public void The_outbox_lease_must_outlast_a_slow_send()
    {
        var errors = StartupValidation.ValidateNotifications(
            "Development", new NotificationOptions { LeaseSeconds = 50 }, new SmtpOptions { TimeoutSeconds = 30 });
        Assert.Contains(errors, e => e.Contains("LeaseSeconds"));
    }

    [Fact]
    public void Production_cannot_switch_the_notification_worker_off()
    {
        var off = new NotificationOptions { WorkerEnabled = false };
        Assert.Contains(StartupValidation.ValidateNotifications("Production", off, new SmtpOptions()),
            e => e.Contains("WorkerEnabled"));
        Assert.DoesNotContain(StartupValidation.ValidateNotifications("Development", off, new SmtpOptions()),
            e => e.Contains("WorkerEnabled"));
    }

    [Fact]
    public void Command_center_settings_are_checked_and_production_needs_https_and_key_encryption()
    {
        var ok = new MopBoss.Server.Admin.AdminOptions { PublicOrigin = "https://www.example.com" };
        var keys = new MopBoss.Server.Admin.KeyProtectionOptions();
        Assert.Contains(StartupValidation.ValidateAdmin("Production", ok, keys), e => e.Contains("DataProtection:CertificatePath"));
        Assert.Contains(StartupValidation.ValidateAdmin("Production", new() { PublicOrigin = "http://www.example.com" }, keys), e => e.Contains("https"));
        Assert.Contains(StartupValidation.ValidateAdmin("Production", new(), keys), e => e.Contains("Admin:PublicOrigin"));
        Assert.Contains(StartupValidation.ValidateAdmin("Development", new() { PublicOrigin = "localhost:3000" }, keys), e => e.Contains("bare origin"));
        Assert.Contains(StartupValidation.ValidateAdmin("Development", new() { IdleTimeoutMinutes = 1 }, keys), e => e.Contains("IdleTimeoutMinutes"));
        Assert.Contains(StartupValidation.ValidateAdmin("Development", new() { LinkLifetimeMinutes = 600 }, keys), e => e.Contains("LinkLifetimeMinutes"));
        Assert.Contains(StartupValidation.ValidateAdmin("Development", ok, new() { CertificatePath = "missing.pfx" }), e => e.Contains("does not point"));
        Assert.Empty(StartupValidation.ValidateAdmin("Development", new() { PublicOrigin = "http://localhost:3000" }, keys));
    }

    [Fact]
    public void Proxies_and_origins_are_checked()
    {
        Assert.NotEmpty(StartupValidation.ValidateReverseProxy(new ReverseProxyOptions { KnownProxies = ["not-an-ip"] }));
        Assert.Empty(StartupValidation.ValidateReverseProxy(new ReverseProxyOptions { KnownNetworks = ["10.0.0.0/24"] }));
        Assert.NotEmpty(StartupValidation.ValidateSiteOrigins("Production", []));
        Assert.NotEmpty(StartupValidation.ValidateSiteOrigins("Production", ["http://www.example.test"]));
        Assert.NotEmpty(StartupValidation.ValidateSiteOrigins("Production", ["https://www.example.test/path"]));
        Assert.Empty(StartupValidation.ValidateSiteOrigins("Production", ["https://www.example.test"]));
    }

    // ---------- Hosted development (dev.mopboss513.com): MB-Dev with Production's hardening ----------

    private const string HostedDev = StartupValidation.HostedDevelopment;

    [Fact]
    public void The_hosted_development_site_needs_an_encrypted_connection_but_may_trust_a_local_certificate()
    {
        Assert.Contains(StartupValidation.ValidateDatabase(HostedDev, $"{Server}Database=MB-Dev;Encrypt=False").Errors,
            e => e.Contains("encrypted"));
        Assert.Empty(StartupValidation.ValidateDatabase(HostedDev, $"{Server}Database=MB-Dev;Encrypt=True;TrustServerCertificate=True").Errors);
    }

    [Fact]
    public void The_hosted_development_site_can_only_ever_email_the_test_inbox()
    {
        Assert.Empty(StartupValidation.ValidateSmtp(HostedDev, new SmtpOptions())); // logs only
        // Even a relay on the same machine needs the test inbox: the site is public.
        Assert.Contains(StartupValidation.ValidateSmtp(HostedDev, Smtp("127.0.0.1", security: SmtpSecurity.None)),
            e => e.Contains("DevelopmentRecipientOverride"));
        Assert.Contains(StartupValidation.ValidateSmtp(HostedDev, Smtp("smtp.example.test")),
            e => e.Contains("DevelopmentRecipientOverride"));
        Assert.Contains(StartupValidation.ValidateSmtp(HostedDev, Smtp("smtp.example.test", "inbox@example.test", SmtpSecurity.None)),
            e => e.Contains("StartTls"));
        Assert.Contains(StartupValidation.ValidateSmtp(HostedDev, Smtp("smtp.example.test", "linda@example.test")),
            e => e.Contains("separate test inbox"));
        Assert.Empty(StartupValidation.ValidateSmtp(HostedDev, Smtp("smtp.example.test", "inbox@example.test")));
        Assert.Empty(StartupValidation.ValidateSmtp(HostedDev, Smtp("127.0.0.1", "inbox@example.test", SmtpSecurity.None)));
    }

    [Fact]
    public void The_hosted_development_site_gets_production_rules_for_origins_keys_secrets_and_photos()
    {
        var keys = new MopBoss.Server.Admin.KeyProtectionOptions();
        Assert.Contains(StartupValidation.ValidateAdmin(HostedDev, new(), keys), e => e.Contains("Admin:PublicOrigin"));
        Assert.Contains(StartupValidation.ValidateAdmin(HostedDev, new() { PublicOrigin = "http://dev.example.test" }, keys), e => e.Contains("https"));
        Assert.Contains(StartupValidation.ValidateAdmin(HostedDev, new() { PublicOrigin = "https://dev.example.test" }, keys),
            e => e.Contains("DataProtection:CertificatePath"));
        Assert.NotEmpty(StartupValidation.ValidateSiteOrigins(HostedDev, []));
        Assert.NotEmpty(StartupValidation.ValidateSiteOrigins(HostedDev, ["http://dev.example.test"]));
        Assert.Empty(StartupValidation.ValidateSiteOrigins(HostedDev, ["https://dev.example.test"]));
        Assert.Contains(StartupValidation.ValidateSiteRefresh(HostedDev, new MopBoss.Server.Content.SiteOptions
        {
            RevalidateUrl = "http://127.0.0.1:3100/hooks/revalidate",
            SharedSecret = "local-development-only-shared-secret-never-use-in-production",
        }), e => e.Contains("local development value"));
        Assert.Contains(StartupValidation.ValidateMedia(HostedDev, new MopBoss.Server.Media.MediaOptions(), AppContext.BaseDirectory),
            e => e.Contains("Media:Root"));
        Assert.True(StartupValidation.IsHosted(HostedDev));
        Assert.False(StartupValidation.IsHosted("Development"));
    }

    [Fact]
    public void A_settings_file_overrides_appsettings_but_not_environment_variables()
    {
        var appsettings = Path.Combine(Path.GetTempPath(), $"mopboss-appsettings-{Guid.NewGuid():N}.json");
        var file = Path.Combine(Path.GetTempPath(), $"mopboss-settings-{Guid.NewGuid():N}.json");
        File.WriteAllText(appsettings, """{ "A": "appsettings", "B": "appsettings", "C": "appsettings" }""");
        File.WriteAllText(file, """{ "A": "file", "B": "file" }""");
        try
        {
            var config = new ConfigurationManager();
            config.AddJsonFile(appsettings);
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["B"] = "environment" });
            SettingsFile.Add(config, file);
            Assert.Equal("file", config["A"]);
            Assert.Equal("environment", config["B"]);
            Assert.Equal("appsettings", config["C"]);
        }
        finally
        {
            File.Delete(appsettings);
            File.Delete(file);
        }
    }

    [Fact]
    public void A_named_settings_file_must_exist_and_be_absolute()
    {
        var config = new ConfigurationManager();
        SettingsFile.Add(config, null); // not set: nothing happens
        Assert.Throws<InvalidOperationException>(() => SettingsFile.Add(config, "relative.json"));
        Assert.Throws<InvalidOperationException>(() =>
            SettingsFile.Add(config, Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.json")));
    }

    [Fact]
    public void The_api_refuses_to_start_when_development_points_at_production()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:MopBoss", "Server=sql.example.test;Database=MB-Prod;Encrypt=True");
        });

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("must use MB-Dev", ex.ToString());
    }
}
