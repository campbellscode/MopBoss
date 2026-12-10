using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Admin;
using MopBoss.Server.Content;
using MopBoss.Server.Data;

namespace MopBoss.Server.Media;

/// <summary>
/// Serves photo variants. A photo is public only while the published gallery uses it; a
/// signed-in admin (two-step) can also see unpublished photos, privately, for the library and
/// draft previews. Everyone else gets 404, the same as for an id that doesn't exist.
/// </summary>
[ApiController]
[Route("media")]
public class PublicMediaController(
    MopBossDbContext db, IMediaStorage storage, ContentReferences references, IAuthorizationService authorization)
    : ControllerBase
{
    [HttpGet("{publicId}/{width:int}.webp")]
    [HttpHead("{publicId}/{width:int}.webp")]
    public async Task<IActionResult> Get(string publicId, int width, CancellationToken ct)
    {
        if (!FileSystemMediaStorage.IsPublicId(publicId)) return NotFound();
        var asset = await db.MediaAssets.AsNoTracking()
            .Where(a => a.PublicId == publicId)
            .Select(a => new { a.Id, a.Variants, a.ArchivedAtUtc })
            .SingleOrDefaultAsync(ct);
        if (asset is null || !asset.Variants.Split(',').Contains(width.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            return NotFound();

        var isPublic = asset.ArchivedAtUtc is null && (await references.PublishedPhotoIdsAsync(ct)).Contains(asset.Id);
        if (!isPublic && !await IsAdminAsync()) return NotFound();

        var stream = storage.OpenRead(publicId, width);
        if (stream is null) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        if (isPublic)
        {
            // The address changes when the photo is replaced, so a day of caching is safe; it
            // also limits how long a removed photo lingers in caches.
            Response.Headers.CacheControl = "public, max-age=86400";
        }
        else
        {
            Response.Headers.CacheControl = "no-store, private";
            Response.Headers["X-Robots-Tag"] = "noindex";
        }
        return File(stream, "image/webp", enableRangeProcessing: false);
    }

    private async Task<bool> IsAdminAsync()
    {
        var result = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!result.Succeeded || result.Principal is null) return false;
        return (await authorization.AuthorizeAsync(result.Principal, AdminPolicies.Mfa)).Succeeded;
    }
}
