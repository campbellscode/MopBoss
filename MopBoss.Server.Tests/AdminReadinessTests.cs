using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Admin;
using MopBoss.Server.Data;
using MopBoss.Server.Tests.Support;

namespace MopBoss.Server.Tests;

/// <summary>
/// A database without the Command Center's migrations (no DataProtectionKeys, no Identity
/// tables) must produce a plain "not set up" answer, never an unhandled cryptographic or
/// SQL exception, and must never weaken sign-in to get there.
/// </summary>
[Collection(SqlServerCollection.Name)]
public class AdminReadinessTests(SqlServerFixture sql)
{
    private static Task AssertNotSetUpAsync(HttpResponseMessage res) =>
        AssertUnavailableAsync(res, CommandCenterReadinessMiddleware.NotSetUp);

    private static async Task AssertUnavailableAsync(HttpResponseMessage res, string detail)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("no-store", res.Headers.CacheControl!.ToString());
        Assert.NotNull(res.Headers.RetryAfter);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(CommandCenterReadinessMiddleware.Code, body.GetProperty("code").GetString());
        Assert.Equal(detail, body.GetProperty("detail").GetString());
        var text = body.GetRawText();
        Assert.DoesNotContain("DataProtectionKeys", text);
        Assert.DoesNotContain("Exception", text);
        Assert.DoesNotContain("Password", text, StringComparison.OrdinalIgnoreCase);
    }

    private static WebApplicationFactory<Program> WithCheckTimeout(AdminApiFactory factory, TimeSpan timeout) =>
        factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
        {
            services.RemoveAll<CommandCenterReadiness>();
            services.AddSingleton(sp => new CommandCenterReadiness(
                sp.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System,
                sp.GetRequiredService<ILogger<CommandCenterReadiness>>(), timeout));
        }));

    [Fact]
    public async Task A_wrong_database_password_is_reported_as_an_access_problem_not_missing_migrations()
    {
        var cs = await sql.NewMigratedDatabaseAsync();
        var wrong = new SqlConnectionStringBuilder(cs) { Password = "not-the-password-1A!" }.ConnectionString;
        await using var baseFactory = new AdminApiFactory(wrong);
        await using var factory = WithCheckTimeout(baseFactory, TimeSpan.FromSeconds(5));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        var started = System.Diagnostics.Stopwatch.StartNew();
        await AssertUnavailableAsync(await client.GetAsync("/api/admin/auth/session"), CommandCenterReadinessMiddleware.DatabaseAccess);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(15), $"took {started.Elapsed}");
    }

    [Fact]
    public async Task A_connection_to_another_environments_database_switches_the_Command_Center_off()
    {
        // A fully migrated database, but the server reports a name this environment may not use.
        var cs = await sql.NewMigratedDatabaseAsync();
        await using var baseFactory = new AdminApiFactory(cs);
        await using var factory = baseFactory.WithWebHostBuilder(b => b.ConfigureServices(services =>
        {
            services.RemoveAll<CommandCenterReadiness>();
            services.AddSingleton(sp => new CommandCenterReadiness(
                sp.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System,
                sp.GetRequiredService<ILogger<CommandCenterReadiness>>(), expectedDatabase: "MB-Prod"));
        }));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        await AssertUnavailableAsync(await client.GetAsync("/api/admin/auth/session"), CommandCenterReadinessMiddleware.WrongDatabase);
    }

    [Fact]
    public async Task An_unreachable_database_answers_within_the_check_timeout()
    {
        var cs = await sql.NewEmptyDatabaseAsync();
        // Nothing listens on port 1: every connection attempt fails, and the retry policy would
        // otherwise keep the request waiting.
        var nowhere = new SqlConnectionStringBuilder(cs) { DataSource = "127.0.0.1,1", ConnectTimeout = 2 }.ConnectionString;
        await using var baseFactory = new AdminApiFactory(nowhere);
        await using var factory = WithCheckTimeout(baseFactory, TimeSpan.FromSeconds(3));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        var started = System.Diagnostics.Stopwatch.StartNew();
        await AssertUnavailableAsync(await client.GetAsync("/api/admin/auth/session"), CommandCenterReadinessMiddleware.DatabaseDown);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(10), $"took {started.Elapsed}");
    }

    [Fact]
    public async Task An_unmigrated_database_gives_a_plain_not_set_up_answer()
    {
        await using var factory = new AdminApiFactory(await sql.NewEmptyDatabaseAsync());
        using var device = factory.NewDevice();

        await AssertNotSetUpAsync(await device.GetAsync("/api/admin/antiforgery"));
        await AssertNotSetUpAsync(await device.GetAsync("/api/admin/auth/session"));
        await AssertNotSetUpAsync(await device.Http.PostAsJsonAsync("/api/admin/auth/sign-in", new { email = "a@example.test", password = "x" }));

        // A stale sign-in cookie from another database can't reach the key ring either.
        var withCookie = new HttpRequestMessage(HttpMethod.Get, "/api/admin/requests");
        withCookie.Headers.Add("Cookie", "__Host-mb-admin=CfDJ8-not-a-real-cookie");
        await AssertNotSetUpAsync(await device.Http.SendAsync(withCookie));
    }

    [Fact]
    public async Task The_admin_works_once_the_migrations_are_applied_without_a_restart()
    {
        var cs = await sql.NewEmptyDatabaseAsync();
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        await using var baseFactory = new AdminApiFactory(cs);
        await using var factory = baseFactory.WithWebHostBuilder(b => b.ConfigureServices(services =>
        {
            services.RemoveAll<CommandCenterReadiness>();
            services.AddSingleton(sp => new CommandCenterReadiness(
                sp.GetRequiredService<IServiceScopeFactory>(), clock, sp.GetRequiredService<ILogger<CommandCenterReadiness>>()));
        }));
        using var device = new AdminClient(factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = true,
            AllowAutoRedirect = false,
        }));
        await AssertNotSetUpAsync(await device.GetAsync("/api/admin/antiforgery"));

        await using (var db = new MopBossDbContext(new DbContextOptionsBuilder<MopBossDbContext>().UseSqlServer(cs).Options))
            await db.Database.MigrateAsync();
        await AssertNotSetUpAsync(await device.GetAsync("/api/admin/antiforgery")); // still the cached answer
        clock.Now += TimeSpan.FromSeconds(16); // then re-checked

        Assert.Equal(HttpStatusCode.OK, (await device.GetAsync("/api/admin/antiforgery")).StatusCode);
        Assert.Equal("signed-out", await device.StateAsync());
    }

    [Fact]
    public async Task Public_endpoints_are_not_gated()
    {
        await using var factory = new AdminApiFactory(await sql.NewEmptyDatabaseAsync());
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Storage_failures_are_recognised_even_when_wrapped(bool wrapped)
    {
        var inner = new System.Security.Cryptography.CryptographicException("key ring");
        Exception ex = wrapped ? new InvalidOperationException("outer", inner) : inner;
        Assert.True(CommandCenterReadinessMiddleware.IsStorageFailure(ex));
        Assert.False(CommandCenterReadinessMiddleware.IsStorageFailure(new InvalidOperationException("unrelated")));
    }
}
