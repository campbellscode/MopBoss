using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Content;
using MopBoss.Server.Data;

namespace MopBoss.Server.Quotes;

public enum ServiceMatch
{
    /// <summary>Offered now. The request stores the current name.</summary>
    Offered,

    /// <summary>A real service that has been switched off (or removed) since the page loaded.</summary>
    NotOffered,

    /// <summary>Not a service this website has ever listed.</summary>
    Unknown,
}

public sealed record ServiceResolution(ServiceMatch Match, CatalogService? Service, IReadOnlyList<CatalogService> Offered);

/// <summary>
/// The services customers can ask for right now: the published Services list from the
/// Command Center, or the built-in list until one is published. Quote submissions are
/// checked against this on the server; the browser's copy of the list is never trusted.
/// </summary>
public class ServiceCatalog(MopBossDbContext db)
{
    public async Task<IReadOnlyList<CatalogService>> CurrentAsync(CancellationToken ct)
    {
        var body = await db.ContentRevisions.AsNoTracking()
            .Where(r => r.DocumentKey == ContentSchema.Services && r.State == RevisionState.Published)
            .Select(r => r.BodyJson)
            .FirstOrDefaultAsync(ct);
        return body is null ? QuoteCatalog.Default.DefaultServices : Parse(body);
    }

    /// <summary>
    /// Matches what the form sent: by key (current forms), or by name (forms loaded before
    /// keys existed). Keys survive renames; names are matched case-insensitively.
    /// </summary>
    public async Task<ServiceResolution> ResolveAsync(string? key, string? name, CancellationToken ct)
    {
        var current = await CurrentAsync(ct);
        var offered = current.Where(s => s.Offered).ToArray();
        var found = !string.IsNullOrWhiteSpace(key)
            ? current.FirstOrDefault(s => s.Key == key.Trim())
            : current.FirstOrDefault(s => string.Equals(s.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (found is not null)
            return new ServiceResolution(found.Offered ? ServiceMatch.Offered : ServiceMatch.NotOffered, found, offered);

        // Removed from the list since the page loaded (or a key from the built-in list).
        var known = !string.IsNullOrWhiteSpace(key)
            ? QuoteCatalog.Default.DefaultServices.Any(s => s.Key == key.Trim())
              || await db.QuoteRequests.AnyAsync(q => q.ServiceKey == key.Trim(), ct)
            : QuoteCatalog.Default.DefaultServices.Any(s => string.Equals(s.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
        return new ServiceResolution(known ? ServiceMatch.NotOffered : ServiceMatch.Unknown, null, offered);
    }

    internal static IReadOnlyList<CatalogService> Parse(string bodyJson)
    {
        using var doc = JsonDocument.Parse(bodyJson);
        return doc.RootElement.GetProperty("items").EnumerateArray()
            .Select(e => new CatalogService(
                e.GetProperty("key").GetString()!,
                e.GetProperty("name").GetString()!,
                e.GetProperty("quoteHint").GetString()!,
                e.GetProperty("offered").GetBoolean()))
            .ToArray();
    }
}
