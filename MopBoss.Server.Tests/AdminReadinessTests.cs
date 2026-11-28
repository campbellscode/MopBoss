using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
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
    private static async Task AssertNotSetUpAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("no-store", res.Headers.CacheControl!.ToString());
        Assert.NotNull(res.Headers.RetryAfter);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(CommandCenterReadinessMiddleware.Code, body.GetProperty("code").GetString());
        Assert.Equal(CommandCenterReadinessMiddleware.NotSetUp, body.GetProperty("detail").GetString());
        var text = body.GetRawText();
        Assert.DoesNotContain("DataProtectionKeys", text);
        Assert.DoesNotContain("Exception", text);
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
