using System.Text.Json;

namespace MopBoss.Server.Quotes;

/// <summary>A service as the contact form offers it. The key never changes; the name can.</summary>
public sealed record CatalogService(string Key, string Name, string Hint, bool Offered = true);

/// <summary>
/// The built-in services the contact form offers, read from the same
/// mopboss.client/src/content/contact-options.json the website uses (embedded at build).
/// <see cref="DefaultServices"/> applies until services are published from the Command
/// Center (see <see cref="ServiceCatalog"/>).
/// </summary>
public sealed class QuoteCatalog
{
    public required IReadOnlyList<CatalogService> DefaultServices { get; init; }

    public static QuoteCatalog Default { get; } = LoadEmbedded();

    private static QuoteCatalog LoadEmbedded()
    {
        using var stream = typeof(QuoteCatalog).Assembly.GetManifestResourceStream("contact-options.json")
            ?? throw new InvalidOperationException("Embedded contact-options.json is missing.");
        using var doc = JsonDocument.Parse(stream);
        return new QuoteCatalog
        {
            DefaultServices = doc.RootElement.GetProperty("services").EnumerateArray()
                .Select(e => new CatalogService(
                    e.GetProperty("key").GetString()!, e.GetProperty("name").GetString()!, e.GetProperty("hint").GetString()!))
                .ToArray(),
        };
    }
}
