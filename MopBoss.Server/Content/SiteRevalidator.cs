using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace MopBoss.Server.Content;

public class SiteOptions
{
    public const string Section = "Site";

    /// <summary>The website's revalidation hook, e.g. http://127.0.0.1:3000/hooks/revalidate (server to server).</summary>
    public string? RevalidateUrl { get; set; }

    /// <summary>
    /// Shared secret (32+ characters) between the API and the website server. Signs refresh
    /// requests (API to website) and draft-preview reads (website to API). Same value as the
    /// website's MOPBOSS_SITE_SECRET. Never sent to browsers.
    /// </summary>
    public string? SharedSecret { get; set; }

    /// <summary>How often the website re-reads content on its own if a refresh request is missed.</summary>
    public const int SafetyRefreshMinutes = 5;
}

public enum RevalidationResult { Updated, NotConfigured, Failed }

public interface ISiteRevalidator
{
    Task<RevalidationResult> RevalidateAsync(IReadOnlyCollection<string> documentKeys, CancellationToken cancellationToken);
}

/// <summary>
/// Tells the website that published content changed, so the affected pages are rebuilt now
/// instead of at the next safety refresh. The request is signed (HMAC-SHA256 over timestamp
/// and body) and time-limited; the website rejects anything else.
/// </summary>
public sealed class SiteRevalidator(HttpClient http, IOptions<SiteOptions> options, TimeProvider clock, ILogger<SiteRevalidator> logger)
    : ISiteRevalidator
{
    public const string SignatureHeader = "X-MB-Signature";
    public const string TimestampHeader = "X-MB-Timestamp";

    public async Task<RevalidationResult> RevalidateAsync(IReadOnlyCollection<string> documentKeys, CancellationToken cancellationToken)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.RevalidateUrl) || string.IsNullOrWhiteSpace(o.SharedSecret)) return RevalidationResult.NotConfigured;
        var body = JsonSerializer.Serialize(new { documents = documentKeys });
        var timestamp = clock.GetUtcNow().ToUnixTimeSeconds().ToString();
        var signature = Sign(o.SharedSecret, timestamp, body);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, o.RevalidateUrl) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            request.Headers.Add(TimestampHeader, timestamp);
            request.Headers.Add(SignatureHeader, signature);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await http.SendAsync(request, cts.Token);
            if (response.IsSuccessStatusCode) return RevalidationResult.Updated;
            logger.LogWarning("Website refresh request was refused ({Status}). Pages update at the next safety refresh.", (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Website refresh request failed ({Error}). Pages update at the next safety refresh.", ex.GetType().Name);
        }
        return RevalidationResult.Failed;
    }

    /// <summary>True if the request was signed with the shared secret within the last five minutes.</summary>
    public static bool Verify(string? secret, string? timestamp, string? signature, string body, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(secret) || !long.TryParse(timestamp, out var ts) || string.IsNullOrEmpty(signature)) return false;
        if (Math.Abs(now.ToUnixTimeSeconds() - ts) > 300) return false;
        var expected = Encoding.UTF8.GetBytes(Sign(secret, timestamp!, body));
        return CryptographicOperations.FixedTimeEquals(expected, Encoding.UTF8.GetBytes(signature));
    }

    public static string Sign(string secret, string timestamp, string body) =>
        "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}")));
}
