using System.Text.Json;

namespace MopBoss.Server.Quotes;

/// <summary>A service as the quote form offers it. The key never changes; the name can.</summary>
public sealed record CatalogService(string Key, string Name, string Hint, bool Offered = true);

/// <summary>
/// The quote-form choices the website offers, read from the same
/// mopboss.client/src/content/quote-options.json the website uses (embedded at build).
/// Anything outside these lists is rejected. <see cref="DefaultServices"/> applies until
/// services are published from the Command Center (see <see cref="ServiceCatalog"/>).
/// </summary>
public sealed class QuoteCatalog
{
    public required IReadOnlyList<CatalogService> DefaultServices { get; init; }
    public required IReadOnlySet<string> Properties { get; init; }
    public required IReadOnlySet<string> Sizes { get; init; }
    public required IReadOnlySet<string> Frequencies { get; init; }
    public required (int Min, int Max) Bedrooms { get; init; }
    public required (int Min, int Max) Bathrooms { get; init; }

    public static QuoteCatalog Default { get; } = LoadEmbedded();

    private static QuoteCatalog LoadEmbedded()
    {
        using var stream = typeof(QuoteCatalog).Assembly.GetManifestResourceStream("quote-options.json")
            ?? throw new InvalidOperationException("Embedded quote-options.json is missing.");
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        IReadOnlySet<string> Set(string name) =>
            root.GetProperty(name).EnumerateArray().Select(e => e.GetString()!).ToHashSet(StringComparer.Ordinal);
        (int, int) Range(string name) =>
            (root.GetProperty(name).GetProperty("min").GetInt32(), root.GetProperty(name).GetProperty("max").GetInt32());

        return new QuoteCatalog
        {
            DefaultServices = root.GetProperty("services").EnumerateArray()
                .Select(e => new CatalogService(
                    e.GetProperty("key").GetString()!, e.GetProperty("name").GetString()!, e.GetProperty("hint").GetString()!))
                .ToArray(),
            Properties = Set("properties"),
            Sizes = Set("sizes"),
            Frequencies = Set("frequencies"),
            Bedrooms = Range("bedrooms"),
            Bathrooms = Range("bathrooms"),
        };
    }
}
