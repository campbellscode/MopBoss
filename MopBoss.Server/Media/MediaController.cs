using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MopBoss.Server.Admin;
using MopBoss.Server.Content;
using MopBoss.Server.Data;

namespace MopBoss.Server.Media;

public record MediaItem(Guid Id, string Src, string FileName, int Width, int Height, long Bytes, IReadOnlyList<int> Widths,
    string AltText, bool PermissionConfirmed, DateTimeOffset UploadedAt, bool Archived, bool OnWebsite, bool InDraft, string Token);
public record MediaUpdate(string? AltText, bool? PermissionConfirmed, string Token);
public record MediaTokenRequest(string Token);

/// <summary>
/// The photo library. Uploads are re-encoded (see <see cref="ImageProcessor"/>) and stored
/// under an unguessable id; nothing is public until a published gallery uses it.
/// </summary>
[ApiController]
[Route("api/admin/media")]
[Authorize(Policy = "perm:" + Permissions.MediaManage)]
public class MediaController(
    MopBossDbContext db, ImageProcessor processor, IMediaStorage storage, ContentReferences references,
    ISiteRevalidator site, AuditLog audit, TimeProvider clock, IOptions<MediaOptions> options, ILogger<MediaController> logger)
    : ControllerBase
{
    /// <summary>Upload ceiling for this endpoint (the rest of the API keeps its 64 KB limit).</summary>
    public const long MaxRequestBytes = 26 * 1024 * 1024;

    private Guid? UserId() => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private static string Token(MediaAsset a) => Convert.ToBase64String(a.RowVersion);

    private static MediaItem View(MediaAsset a, (bool Published, bool Draft) usage) => new(
        a.Id, $"/media/{a.PublicId}", a.FileName, a.Width, a.Height, a.Bytes, a.VariantWidths, a.AltText,
        a.PermissionConfirmed, a.CreatedAtUtc, a.ArchivedAtUtc is not null, usage.Published, usage.Draft, Token(a));

    private static object Problem(string detail, int status = 400) => new { title = detail, detail, status };

    [HttpGet]
    public async Task<MediaItem[]> List([FromQuery] bool archived = false, CancellationToken ct = default)
    {
        var usage = await references.UsageAsync(ct);
        var assets = await db.MediaAssets.AsNoTracking()
            .Where(a => archived ? a.ArchivedAtUtc != null : a.ArchivedAtUtc == null)
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(500)
            .ToListAsync(ct);
        return assets.Select(a => View(a, usage.GetValueOrDefault(a.Id))).ToArray();
    }

    [HttpPost]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<ActionResult<MediaItem>> Upload(IFormFile? file, CancellationToken ct)
    {
        var processed = await ProcessAsync(file, ct);
        if (processed.Error is not null) return BadRequest(Problem(processed.Error));

        var now = clock.GetUtcNow();
        var asset = new MediaAsset
        {
            Id = Guid.NewGuid(),
            PublicId = MediaAsset.NewPublicId(),
            FileName = CleanName(file!.FileName),
            Width = processed.Image!.Width,
            Height = processed.Image.Height,
            Bytes = processed.Image.Variants.Sum(v => (long)v.Webp.Length),
            Variants = string.Join(',', processed.Image.Variants.Select(v => v.Width)),
            CreatedBy = UserId(),
            CreatedAtUtc = now,
            UpdatedBy = UserId(),
            UpdatedAtUtc = now,
        };
        await storage.SaveAsync(asset.PublicId, processed.Image.Variants, ct);
        db.MediaAssets.Add(asset);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            storage.Delete(asset.PublicId); // no orphaned files if the row can't be saved
            throw;
        }
        await audit.WriteAsync("media.upload", true, targetType: "Media", targetId: asset.Id.ToString(), summary: asset.FileName);
        return View(asset, default);
    }

    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<MediaItem>> Update(Guid id, MediaUpdate request, CancellationToken ct)
    {
        var asset = await db.MediaAssets.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (asset is null) return NotFound();
        if (Token(asset) != request.Token) return Conflict(Problem(ContentController.Changed, 409));
        if (request.AltText is not null)
        {
            var alt = request.AltText.Trim();
            if (alt.Length > MediaLimits.AltText || alt.Any(char.IsControl))
                return BadRequest(Problem($"Keep the description to {MediaLimits.AltText} characters on one line."));
            asset.AltText = alt;
        }
        if (request.PermissionConfirmed is { } permission && permission != asset.PermissionConfirmed)
        {
            if (!permission && (await references.UsageAsync(ct)).GetValueOrDefault(id).Published)
                return BadRequest(Problem("This photo is on your website. Remove it from the gallery and publish before withdrawing permission."));
            asset.PermissionConfirmed = permission;
            asset.PermissionConfirmedBy = permission ? UserId() : null;
            asset.PermissionConfirmedAtUtc = permission ? clock.GetUtcNow() : null;
        }
        asset.UpdatedBy = UserId();
        asset.UpdatedAtUtc = clock.GetUtcNow();
        db.Entry(asset).Property(a => a.RowVersion).OriginalValue = Convert.FromBase64String(request.Token);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Problem(ContentController.Changed, 409)); }
        await audit.WriteAsync("media.update", true, targetType: "Media", targetId: id.ToString(),
            summary: request.PermissionConfirmed is { } p ? (p ? "Permission confirmed" : "Permission withdrawn") : "Description changed");
        return View(asset, (await references.UsageAsync(ct)).GetValueOrDefault(id));
    }

    /// <summary>
    /// Replaces the picture but keeps its place in the gallery. It gets a new public address
    /// (so nobody's cache shows the old one) and needs permission confirmed again.
    /// </summary>
    [HttpPost("{id:guid}/replace")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<ActionResult<MediaItem>> Replace(Guid id, IFormFile? file, [FromForm] string? token,
        [FromForm] bool permissionConfirmed, CancellationToken ct)
    {
        var asset = await db.MediaAssets.SingleOrDefaultAsync(a => a.Id == id && a.ArchivedAtUtc == null, ct);
        if (asset is null) return NotFound();
        if (token is null || Token(asset) != token) return Conflict(Problem(ContentController.Changed, 409));
        var usage = (await references.UsageAsync(ct)).GetValueOrDefault(id);
        if (usage.Published && !permissionConfirmed)
            return BadRequest(Problem("This photo is on your website. Confirm you have permission to show the new photo."));

        var processed = await ProcessAsync(file, ct);
        if (processed.Error is not null) return BadRequest(Problem(processed.Error));

        var oldPublicId = asset.PublicId;
        asset.PublicId = MediaAsset.NewPublicId();
        asset.FileName = CleanName(file!.FileName);
        asset.Width = processed.Image!.Width;
        asset.Height = processed.Image.Height;
        asset.Bytes = processed.Image.Variants.Sum(v => (long)v.Webp.Length);
        asset.Variants = string.Join(',', processed.Image.Variants.Select(v => v.Width));
        asset.PermissionConfirmed = permissionConfirmed;
        asset.PermissionConfirmedBy = permissionConfirmed ? UserId() : null;
        asset.PermissionConfirmedAtUtc = permissionConfirmed ? clock.GetUtcNow() : null;
        asset.UpdatedBy = UserId();
        asset.UpdatedAtUtc = clock.GetUtcNow();
        db.Entry(asset).Property(a => a.RowVersion).OriginalValue = Convert.FromBase64String(token);
        await storage.SaveAsync(asset.PublicId, processed.Image.Variants, ct);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            storage.Delete(asset.PublicId);
            return Conflict(Problem(ContentController.Changed, 409));
        }
        DeleteQuietly(oldPublicId);
        await audit.WriteAsync("media.replace", true, targetType: "Media", targetId: id.ToString(), summary: asset.FileName);
        if (usage.Published) await site.RevalidateAsync([ContentSchema.Gallery], ct);
        return View(asset, usage);
    }

    [HttpPost("{id:guid}/archive")]
    public async Task<ActionResult<MediaItem>> Archive(Guid id, MediaTokenRequest request, CancellationToken ct)
    {
        var asset = await db.MediaAssets.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (asset is null) return NotFound();
        if (Token(asset) != request.Token) return Conflict(Problem(ContentController.Changed, 409));
        var usage = (await references.UsageAsync(ct)).GetValueOrDefault(id);
        if (usage.Published || usage.Draft)
            return BadRequest(Problem("This photo is used in the gallery. Remove it there (and publish) before archiving it."));
        asset.ArchivedAtUtc = clock.GetUtcNow();
        asset.UpdatedBy = UserId();
        asset.UpdatedAtUtc = clock.GetUtcNow();
        db.Entry(asset).Property(a => a.RowVersion).OriginalValue = Convert.FromBase64String(request.Token);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Problem(ContentController.Changed, 409)); }
        await audit.WriteAsync("media.archive", true, targetType: "Media", targetId: id.ToString(), summary: asset.FileName);
        return View(asset, usage);
    }

    [HttpPost("{id:guid}/restore")]
    public async Task<ActionResult<MediaItem>> Restore(Guid id, MediaTokenRequest request, CancellationToken ct)
    {
        var asset = await db.MediaAssets.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (asset is null) return NotFound();
        if (Token(asset) != request.Token) return Conflict(Problem(ContentController.Changed, 409));
        asset.ArchivedAtUtc = null;
        asset.UpdatedBy = UserId();
        asset.UpdatedAtUtc = clock.GetUtcNow();
        db.Entry(asset).Property(a => a.RowVersion).OriginalValue = Convert.FromBase64String(request.Token);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Problem(ContentController.Changed, 409)); }
        await audit.WriteAsync("media.restore", true, targetType: "Media", targetId: id.ToString(), summary: asset.FileName);
        return View(asset, default);
    }

    private async Task<(ProcessedImage? Image, string? Error)> ProcessAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return (null, "Choose a photo to upload.");
        if (file.Length > options.Value.MaxUploadBytes)
            return (null, $"That photo is too large. Please use one under {options.Value.MaxUploadBytes / (1024 * 1024)} MB.");
        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        try
        {
            return (await processor.ProcessAsync(buffer.ToArray(), ct), null);
        }
        catch (MediaRejectedException ex)
        {
            logger.LogInformation("Rejected an upload ({Bytes} bytes).", file.Length);
            return (null, ex.Message);
        }
    }

    private void DeleteQuietly(string publicId)
    {
        try { storage.Delete(publicId); }
        catch (Exception ex) { logger.LogWarning(ex, "Could not delete replaced media files."); }
    }

    /// <summary>Just the name (no folders), printable characters only, shortened.</summary>
    public static string CleanName(string? name)
    {
        var bare = Path.GetFileName((name ?? "").Replace('\\', '/').Split('/').Last());
        var clean = new string(bare.Where(c => !char.IsControl(c) && c is not ('<' or '>' or '"')).ToArray()).Trim();
        if (clean.Length == 0) clean = "photo";
        return clean.Length <= MediaLimits.FileName ? clean : clean[..MediaLimits.FileName];
    }
}
