using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MopBoss.Server.Admin;
using MopBoss.Server.Content;
using MopBoss.Server.Data;

namespace MopBoss.Server.Tests.Support;

/// <summary>Captures account emails instead of sending them.</summary>
public sealed class CapturingAccountEmailSender : IAccountEmailSender
{
    public ConcurrentQueue<AccountEmail> Sent { get; } = new();

    public Task SendAsync(AccountEmail email, CancellationToken cancellationToken)
    {
        Sent.Enqueue(email);
        return Task.CompletedTask;
    }

    /// <summary>Account emails go through a background queue; wait for one to arrive.</summary>
    public async Task<AccountEmail> WaitForAsync(AccountEmailKind kind, int timeoutMs = 5000, string? to = null)
    {
        for (var waited = 0; waited < timeoutMs; waited += 25)
        {
            var hit = Sent.LastOrDefault(e => e.Kind == kind && (to is null || e.To == to));
            if (hit is not null) return hit;
            await Task.Delay(25);
        }
        throw new TimeoutException($"No {kind} email was sent.");
    }
}

/// <summary>Records website refresh requests instead of calling a website.</summary>
public sealed class FakeRevalidator : ISiteRevalidator
{
    public RevalidationResult Result { get; set; } = RevalidationResult.Updated;
    public ConcurrentQueue<string[]> Calls { get; } = new();

    public Task<RevalidationResult> RevalidateAsync(IReadOnlyCollection<string> documentKeys, CancellationToken cancellationToken)
    {
        Calls.Enqueue(documentKeys.ToArray());
        return Task.FromResult(Result);
    }
}

/// <summary>The real API (Identity, cookies, antiforgery, sessions) on a disposable SQL Server database, over https.</summary>
public sealed class AdminApiFactory(string connectionString, string environment = "Testing") : WebApplicationFactory<Program>
{
    public CapturingAccountEmailSender Emails { get; } = new();
    public FakeRevalidator Revalidator { get; } = new();
    public const string SharedSecret = "test-shared-secret-0123456789abcdefghij";

    /// <summary>A throwaway photo folder for this test host.</summary>
    public string MediaRoot { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mopboss-media-tests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:MopBoss", connectionString);
        builder.UseSetting("Site:AllowedOrigins:0", "https://mopboss.test");
        builder.UseSetting("Notifications:WorkerEnabled", "false");
        builder.UseSetting("Admin:PublicOrigin", "https://mopboss.test");
        builder.UseSetting("Site:SharedSecret", SharedSecret);
        builder.UseSetting("Media:Root", MediaRoot);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAccountEmailSender>();
            services.AddSingleton<IAccountEmailSender>(Emails);
            services.RemoveAll<ISiteRevalidator>();
            services.AddSingleton<ISiteRevalidator>(Revalidator);
        });
    }

    public AdminClient NewDevice() =>
        new(CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true, AllowAutoRedirect = false }));

    public T Db<T>(Func<MopBossDbContext, T> query)
    {
        using var scope = Services.CreateScope();
        return query(scope.ServiceProvider.GetRequiredService<MopBossDbContext>());
    }
}

/// <summary>One browser: keeps cookies and sends a fresh antiforgery token with every change.</summary>
public sealed class AdminClient(HttpClient http) : IDisposable
{
    public HttpClient Http { get; } = http;

    public async Task<string> TokenAsync()
    {
        var res = await Http.GetFromJsonAsync<JsonElement>("/api/admin/antiforgery");
        return res.GetProperty("token").GetString()!;
    }

    public Task<HttpResponseMessage> PostAsync(string url, object? body = null, bool withToken = true) =>
        SendAsync(HttpMethod.Post, url, body, withToken);

    public Task<HttpResponseMessage> PutAsync(string url, object? body = null, bool withToken = true) =>
        SendAsync(HttpMethod.Put, url, body, withToken);

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null, bool withToken = true)
    {
        var req = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body ?? new { }) };
        if (withToken) req.Headers.Add(AdminSetup.AntiforgeryHeader, await TokenAsync());
        return await Http.SendAsync(req);
    }

    public async Task<HttpResponseMessage> UploadAsync(string url, string fileName, byte[] bytes, IDictionary<string, string>? fields = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        foreach (var (k, v) in fields ?? new Dictionary<string, string>()) form.Add(new StringContent(v), k);
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
        req.Headers.Add(AdminSetup.AntiforgeryHeader, await TokenAsync());
        return await Http.SendAsync(req);
    }

    public Task<HttpResponseMessage> GetAsync(string url) => Http.GetAsync(url);

    public async Task<JsonElement> JsonAsync(HttpResponseMessage res) => await res.Content.ReadFromJsonAsync<JsonElement>();

    public async Task<string> StateAsync() =>
        (await Http.GetFromJsonAsync<JsonElement>("/api/admin/auth/session")).GetProperty("state").GetString()!;

    public void Dispose() => Http.Dispose();
}

/// <summary>RFC 6238 codes, as an authenticator app would show them.</summary>
public static class Totp
{
    public static string Code(string base32Key, DateTimeOffset? at = null)
    {
        var key = Base32(base32Key.Replace(" ", "").ToUpperInvariant());
        var counter = (at ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds() / 30;
        var msg = BitConverter.GetBytes(counter);
        if (BitConverter.IsLittleEndian) Array.Reverse(msg);
        var hash = HMACSHA1.HashData(key, msg);
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6");
    }

    private static byte[] Base32(string s)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = 0; var value = 0; var output = new List<byte>();
        foreach (var c in s.TrimEnd('='))
        {
            value = (value << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8) { output.Add((byte)(value >> (bits - 8))); bits -= 8; }
        }
        return output.ToArray();
    }
}

/// <summary>A fully set-up owner and the secrets a person would hold.</summary>
public sealed record Owner(Guid Id, string Email, string Password, string AuthenticatorKey, string[] RecoveryCodes);

public static class AdminFlows
{
    public const string Password = "correct horse battery staple";

    /// <summary>Server command → setup link → password → authenticator → recovery codes. Leaves <paramref name="device"/> signed in.</summary>
    public static Task<Owner> ProvisionOwnerAsync(AdminApiFactory factory, AdminClient device, string email = "owner@example.test") =>
        ProvisionAsync(factory, device, AdminRoles.Owner, email);

    /// <summary>Provisions an account with the given role and activates it (password + authenticator) on this device.</summary>
    public static async Task<Owner> ProvisionAsync(AdminApiFactory factory, AdminClient device, string role, string email)
    {
        var output = new StringWriter();
        var result = await AdminProvisioning.ProvisionAsync(factory.Services, role, email, role == AdminRoles.Owner ? "Linda Tucker" : "Dev Admin",
            reset: false, printLink: false, output);
        Assert.Equal(0, result.ExitCode);
        var mail = await factory.Emails.WaitForAsync(AccountEmailKind.AccountSetup, to: email);
        var (userId, token) = ParseLink(mail.Link!);

        var setup = await device.PostAsync("/api/admin/auth/setup", new { userId, token, password = Password });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var key = (await device.JsonAsync(await device.GetAsync("/api/admin/auth/mfa"))).GetProperty("sharedKey").GetString()!;
        var confirm = await device.PostAsync("/api/admin/auth/mfa/confirm", new { code = Totp.Code(key) });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var codes = (await device.JsonAsync(confirm)).GetProperty("recoveryCodes").EnumerateArray().Select(c => c.GetString()!).ToArray();
        return new Owner(result.UserId!.Value, email, Password, key, codes);
    }

    public static async Task SignInAsync(AdminClient device, Owner owner)
    {
        var res = await device.PostAsync("/api/admin/auth/sign-in", new { email = owner.Email, password = owner.Password, remember = false });
        Assert.Equal("code-required", (await device.JsonAsync(res)).GetProperty("state").GetString());
        var code = await device.PostAsync("/api/admin/auth/two-factor", new { code = Totp.Code(owner.AuthenticatorKey) });
        Assert.Equal(HttpStatusCode.OK, code.StatusCode);
    }

    public static (Guid UserId, string Token) ParseLink(string link)
    {
        var fragment = link[(link.IndexOf('#') + 1)..];
        var parts = fragment.Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        return (Guid.Parse(parts["u"]), parts["t"]);
    }
}
