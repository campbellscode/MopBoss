using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Data;

namespace MopBoss.Server.Content;

/// <summary>
/// Checks that need the database: gallery photos must be in the library (and not archived),
/// and nothing about a customer goes live without permission and a photo description.
/// </summary>
public class ContentReferences(MopBossDbContext db)
{
    /// <summary>The library photo ids a gallery body uses.</summary>
    public static IReadOnlyList<Guid> PhotoIds(string key, string bodyJson)
    {
        if (key != ContentSchema.Gallery) return [];
        using var doc = JsonDocument.Parse(bodyJson);
        return doc.RootElement.GetProperty("items").EnumerateArray()
            .SelectMany(i => new[] { i.GetProperty("before").GetGuid(), i.GetProperty("after").GetGuid() })
            .Distinct().ToArray();
    }

    /// <summary>An error message, or null when the body may be saved (or published).</summary>
    public async Task<string?> CheckAsync(string key, string bodyJson, bool publishing, CancellationToken ct)
    {
        if (key == ContentSchema.Testimonials && publishing)
        {
            using var doc = JsonDocument.Parse(bodyJson);
            var missing = doc.RootElement.GetProperty("items").EnumerateArray()
                .Where(i => !i.GetProperty("permission").GetBoolean())
                .Select(i => i.GetProperty("firstName").GetString())
                .ToArray();
            return missing.Length == 0 ? null
                : $"Confirm you have permission to show the review from {string.Join(", ", missing)}, or remove it.";
        }

        var ids = PhotoIds(key, bodyJson);
        if (ids.Count == 0) return null;
        var assets = await db.MediaAssets.AsNoTracking()
            .Where(a => ids.Contains(a.Id))
            .Select(a => new { a.Id, a.FileName, a.ArchivedAtUtc, a.AltText, a.PermissionConfirmed })
            .ToListAsync(ct);
        if (assets.Count != ids.Count || assets.Any(a => a.ArchivedAtUtc is not null))
            return "A photo in the gallery has been archived or removed from the library. Choose another photo.";
        if (!publishing) return null;
        var noAlt = assets.Where(a => string.IsNullOrWhiteSpace(a.AltText)).Select(a => a.FileName).ToArray();
        if (noAlt.Length > 0) return $"Describe each photo before publishing (missing for {string.Join(", ", noAlt.Take(3))}).";
        var noPermission = assets.Where(a => !a.PermissionConfirmed).Select(a => a.FileName).ToArray();
        if (noPermission.Length > 0)
            return $"Confirm you have the customer's permission to show each photo (missing for {string.Join(", ", noPermission.Take(3))}).";
        return null;
    }

    /// <summary>Where each photo is used: "published" (on the website) and/or "draft".</summary>
    public async Task<Dictionary<Guid, (bool Published, bool Draft)>> UsageAsync(CancellationToken ct)
    {
        var rows = await db.ContentRevisions.AsNoTracking()
            .Where(r => r.DocumentKey == ContentSchema.Gallery && (r.State == RevisionState.Published || r.State == RevisionState.Draft))
            .Select(r => new { r.State, r.BodyJson })
            .ToListAsync(ct);
        var usage = new Dictionary<Guid, (bool Published, bool Draft)>();
        foreach (var row in rows)
            foreach (var id in PhotoIds(ContentSchema.Gallery, row.BodyJson))
            {
                var (p, d) = usage.GetValueOrDefault(id);
                usage[id] = row.State == RevisionState.Published ? (true, d) : (p, true);
            }
        return usage;
    }

    /// <summary>Photos the published website shows (the only ones served to the public).</summary>
    public async Task<IReadOnlySet<Guid>> PublishedPhotoIdsAsync(CancellationToken ct)
    {
        var body = await db.ContentRevisions.AsNoTracking()
            .Where(r => r.DocumentKey == ContentSchema.Gallery && r.State == RevisionState.Published)
            .Select(r => r.BodyJson)
            .FirstOrDefaultAsync(ct);
        return body is null ? new HashSet<Guid>() : PhotoIds(ContentSchema.Gallery, body).ToHashSet();
    }
}
