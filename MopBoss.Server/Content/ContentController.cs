using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Admin;
using MopBoss.Server.Data;

namespace MopBoss.Server.Content;

public record RevisionView(int Version, string State, JsonElement Body, DateTimeOffset SavedAt, string? SavedBy,
    DateTimeOffset? PublishedAt, string? PublishedBy, int? BasedOnVersion, string Token);
public record DocumentView(string Key, string Label, RevisionView? Published, RevisionView? Draft);
public record DocumentSummary(string Key, string Label, int? PublishedVersion, DateTimeOffset? PublishedAt, string? PublishedBy,
    bool HasDraft, DateTimeOffset? DraftSavedAt, string? DraftSavedBy);
public record HistoryItem(int Version, string State, DateTimeOffset CreatedAt, DateTimeOffset? PublishedAt, string? PublishedBy);
public record SaveDraftRequest(JsonElement Body, string? Token);
public record TokenRequest(string? Token);
public record PublishResult(int Version, string Website, string Message);

/// <summary>
/// Drafts, publishing and history for website content. Editing needs Content.Edit; publishing
/// needs Content.Publish. Drafts are private (admin only). Every save carries the token of the
/// draft it was based on, so two people (or two tabs) can't overwrite each other's work.
/// Publishing is one transaction: the old version is superseded and the draft becomes live.
/// </summary>
[ApiController]
[Route("api/admin/content")]
[Authorize(Policy = AdminPolicies.Mfa)]
public class ContentController(MopBossDbContext db, TimeProvider clock, AuditLog audit, ISiteRevalidator site, ContentReferences references)
    : ControllerBase
{
    public const string Changed = "This was changed somewhere else (another tab or device). Reload to see the latest before saving.";

    [HttpGet]
    [Authorize(Policy = "perm:" + Permissions.ContentEdit)]
    public async Task<DocumentSummary[]> List()
    {
        var rows = await db.ContentRevisions.AsNoTracking()
            .Where(r => r.State == RevisionState.Draft || r.State == RevisionState.Published).ToListAsync();
        var names = await Names(rows.SelectMany(r => new[] { r.UpdatedBy, r.PublishedBy }));
        return ContentSchema.Documents.Select(d =>
        {
            var pub = rows.FirstOrDefault(r => r.DocumentKey == d.Key && r.State == RevisionState.Published);
            var draft = rows.FirstOrDefault(r => r.DocumentKey == d.Key && r.State == RevisionState.Draft);
            return new DocumentSummary(d.Key, d.Label, pub?.Version, pub?.PublishedAtUtc, Name(names, pub?.PublishedBy),
                draft is not null, draft?.UpdatedAtUtc, Name(names, draft?.UpdatedBy));
        }).ToArray();
    }

    [HttpGet("{key}")]
    [Authorize(Policy = "perm:" + Permissions.ContentEdit)]
    public async Task<ActionResult<DocumentView>> Get(string key)
    {
        if (!ContentSchema.IsKnown(key)) return NotFound();
        return await View(key);
    }

    [HttpPut("{key}/draft")]
    [Authorize(Policy = "perm:" + Permissions.ContentEdit)]
    [RequestSizeLimit(ContentLimits.MaxBodyBytes + 4096)]
    public async Task<ActionResult<DocumentView>> SaveDraft(string key, SaveDraftRequest request)
    {
        if (!ContentSchema.IsKnown(key)) return NotFound();
        var outcome = ContentSchema.Validate(key, request.Body);
        if (!outcome.Ok) return BadRequest(AuthController.Problem400(outcome.Error!));
        var referenceError = await references.CheckAsync(key, outcome.CanonicalJson!, publishing: false, HttpContext.RequestAborted);
        if (referenceError is not null) return BadRequest(AuthController.Problem400(referenceError));

        var now = clock.GetUtcNow();
        var draft = await db.ContentRevisions.SingleOrDefaultAsync(r => r.DocumentKey == key && r.State == RevisionState.Draft);
        if (draft is null)
        {
            if (!string.IsNullOrEmpty(request.Token)) return Conflict(Problem409()); // the draft it was based on is gone
            var published = await db.ContentRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.DocumentKey == key && r.State == RevisionState.Published);
            db.ContentRevisions.Add(new ContentRevision
            {
                DocumentKey = key,
                State = RevisionState.Draft,
                BodyJson = outcome.CanonicalJson!,
                Version = await NextVersion(key),
                BasedOnVersion = published?.Version,
                CreatedBy = UserId(),
                CreatedAtUtc = now,
                UpdatedBy = UserId(),
                UpdatedAtUtc = now,
            });
        }
        else
        {
            if (!Matches(draft, request.Token)) return Conflict(Problem409());
            db.Entry(draft).Property(r => r.RowVersion).OriginalValue = Convert.FromBase64String(request.Token!);
            draft.BodyJson = outcome.CanonicalJson!;
            draft.UpdatedBy = UserId();
            draft.UpdatedAtUtc = now;
        }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict(Problem409()); }
        catch (DbUpdateException) { return Conflict(Problem409()); } // another tab created the draft first
        return await View(key);
    }

    [HttpPost("{key}/discard")]
    [Authorize(Policy = "perm:" + Permissions.ContentEdit)]
    public async Task<ActionResult<DocumentView>> Discard(string key, TokenRequest request)
    {
        if (!ContentSchema.IsKnown(key)) return NotFound();
        var draft = await db.ContentRevisions.SingleOrDefaultAsync(r => r.DocumentKey == key && r.State == RevisionState.Draft);
        if (draft is null) return await View(key);
        if (!Matches(draft, request.Token)) return Conflict(Problem409());
        db.Entry(draft).Property(r => r.RowVersion).OriginalValue = Convert.FromBase64String(request.Token!);
        draft.State = RevisionState.Discarded;
        draft.UpdatedBy = UserId();
        draft.UpdatedAtUtc = clock.GetUtcNow();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict(Problem409()); }
        await audit.WriteAsync("content.discard", true, targetType: "Content", targetId: key, summary: $"Draft v{draft.Version} discarded");
        return await View(key);
    }

    [HttpPost("{key}/publish")]
    [Authorize(Policy = "perm:" + Permissions.ContentPublish)]
    public async Task<ActionResult<PublishResult>> Publish(string key, TokenRequest request, CancellationToken cancellationToken)
    {
        if (!ContentSchema.IsKnown(key)) return NotFound();
        var now = clock.GetUtcNow();
        int version;
        var strategy = db.Database.CreateExecutionStrategy();
        try
        {
            version = await strategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                var draft = await db.ContentRevisions.SingleOrDefaultAsync(r => r.DocumentKey == key && r.State == RevisionState.Draft);
                if (draft is null || !Matches(draft, request.Token)) throw new DbUpdateConcurrencyException();
                // Checked inside the transaction: photos, descriptions and permissions as they are now.
                var notReady = await references.CheckAsync(key, draft.BodyJson, publishing: true, cancellationToken);
                if (notReady is not null) throw new NotReadyToPublishException(notReady);
                db.Entry(draft).Property(r => r.RowVersion).OriginalValue = Convert.FromBase64String(request.Token!);
                var current = await db.ContentRevisions.SingleOrDefaultAsync(r => r.DocumentKey == key && r.State == RevisionState.Published);
                if (current is not null)
                {
                    current.State = RevisionState.Superseded;
                    await db.SaveChangesAsync(); // the old version stops being live first (unique "one published" index)
                }
                draft.State = RevisionState.Published;
                draft.PublishedAtUtc = now;
                draft.PublishedBy = UserId();
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                return draft.Version;
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(Problem409());
        }
        catch (NotReadyToPublishException ex)
        {
            return BadRequest(AuthController.Problem400(ex.Message));
        }
        await audit.WriteAsync("content.publish", true, targetType: "Content", targetId: key, summary: $"Published v{version}");

        // Committed. Now tell the website; the message must say what actually happened.
        var refresh = await site.RevalidateAsync([key], cancellationToken);
        return refresh == RevalidationResult.Updated
            ? new PublishResult(version, "updated", "Published. Your website now shows these changes.")
            : new PublishResult(version, "pending",
                $"Published. Your website will show these changes within {SiteOptions.SafetyRefreshMinutes} minutes.");
    }

    [HttpGet("{key}/history")]
    [Authorize(Policy = "perm:" + Permissions.ContentEdit)]
    public async Task<ActionResult<HistoryItem[]>> History(string key)
    {
        if (!ContentSchema.IsKnown(key)) return NotFound();
        var rows = await db.ContentRevisions.AsNoTracking()
            .Where(r => r.DocumentKey == key && (r.State == RevisionState.Published || r.State == RevisionState.Superseded))
            .OrderByDescending(r => r.Version).Take(50).ToListAsync();
        var names = await Names(rows.Select(r => r.PublishedBy));
        return rows.Select(r => new HistoryItem(r.Version, r.State.ToString(), r.CreatedAtUtc, r.PublishedAtUtc, Name(names, r.PublishedBy))).ToArray();
    }

    [HttpGet("{key}/history/{version:int}")]
    [Authorize(Policy = "perm:" + Permissions.ContentEdit)]
    public async Task<ActionResult<JsonElement>> Revision(string key, int version)
    {
        var row = await db.ContentRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.DocumentKey == key && r.Version == version
            && (r.State == RevisionState.Published || r.State == RevisionState.Superseded));
        return row is null ? NotFound() : JsonDocument.Parse(row.BodyJson).RootElement.Clone();
    }

    /// <summary>Copies an earlier published version into the draft, to preview and publish. Never changes the live site directly.</summary>
    [HttpPost("{key}/history/{version:int}/restore")]
    [Authorize(Policy = "perm:" + Permissions.ContentEdit)]
    public async Task<ActionResult<DocumentView>> Restore(string key, int version, TokenRequest request)
    {
        var source = await db.ContentRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.DocumentKey == key && r.Version == version
            && (r.State == RevisionState.Published || r.State == RevisionState.Superseded));
        if (source is null) return NotFound();
        // Fields that can no longer be edited (retired wording) are left out; the rest is restored.
        var (body, retired) = ContentSchema.WithoutRetiredFields(key, JsonDocument.Parse(source.BodyJson).RootElement.Clone());
        var result = await SaveDraft(key, new SaveDraftRequest(body, request.Token));
        if (result.Result is null)
            await audit.WriteAsync("content.restore", true, targetType: "Content", targetId: key,
                summary: $"v{version} copied into the draft" + (retired > 0 ? $"; {retired} retired field(s) left out" : ""));
        return result;
    }

    // ------------------------------------------------------------------ internals
    private async Task<DocumentView> View(string key)
    {
        var rows = await db.ContentRevisions.AsNoTracking()
            .Where(r => r.DocumentKey == key && (r.State == RevisionState.Draft || r.State == RevisionState.Published)).ToListAsync();
        var names = await Names(rows.SelectMany(r => new[] { r.UpdatedBy, r.PublishedBy }));
        RevisionView? ToView(ContentRevision? r) => r is null ? null : new RevisionView(
            r.Version, r.State.ToString(), JsonDocument.Parse(r.BodyJson).RootElement.Clone(), r.UpdatedAtUtc, Name(names, r.UpdatedBy),
            r.PublishedAtUtc, Name(names, r.PublishedBy), r.BasedOnVersion, Convert.ToBase64String(r.RowVersion));
        var label = ContentSchema.Documents.First(d => d.Key == key).Label;
        return new DocumentView(key, label,
            ToView(rows.FirstOrDefault(r => r.State == RevisionState.Published)),
            ToView(rows.FirstOrDefault(r => r.State == RevisionState.Draft)));
    }

    private async Task<int> NextVersion(string key) =>
        (await db.ContentRevisions.Where(r => r.DocumentKey == key).MaxAsync(r => (int?)r.Version) ?? 0) + 1;

    private static bool Matches(ContentRevision r, string? token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        try { return Convert.FromBase64String(token).SequenceEqual(r.RowVersion); }
        catch (FormatException) { return false; }
    }

    private Guid? UserId() => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private async Task<Dictionary<Guid, string>> Names(IEnumerable<Guid?> ids)
    {
        var set = ids.Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToList();
        return set.Count == 0 ? [] : await db.Users.Where(u => set.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
    }

    private static string? Name(Dictionary<Guid, string> names, Guid? id) => id is { } g && names.TryGetValue(g, out var n) ? n : null;

    private static ProblemDetails Problem409() => new() { Status = 409, Title = "Changed elsewhere", Detail = Changed };
}

/// <summary>
/// The website reads published content here (anonymous, read-only). Only published bodies
/// are returned: never drafts, history, names or anything administrative.
/// </summary>
[ApiController]
[Route("api/content")]
public class PublicContentController(MopBossDbContext db, Microsoft.Extensions.Options.IOptions<SiteOptions> site, TimeProvider clock) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Published()
    {
        var rows = await db.ContentRevisions.AsNoTracking().Where(r => r.State == RevisionState.Published)
            .Select(r => new { r.DocumentKey, r.Version, r.BodyJson }).ToListAsync();
        var documents = rows.ToDictionary(r => r.DocumentKey,
            r => new { version = r.Version, body = JsonDocument.Parse(r.BodyJson).RootElement.Clone() });
        return Ok(new { documents, media = await MediaFor(rows.Select(r => (r.DocumentKey, r.BodyJson))) });
    }

    public record MediaInfo(string Src, int Width, int Height, string Alt, IReadOnlyList<int> Widths);

    /// <summary>Address, size and description of each library photo the documents use.</summary>
    private async Task<Dictionary<Guid, MediaInfo>> MediaFor(IEnumerable<(string Key, string BodyJson)> documents)
    {
        var ids = documents.SelectMany(d => ContentReferences.PhotoIds(d.Key, d.BodyJson)).Distinct().ToArray();
        if (ids.Length == 0) return [];
        var assets = await db.MediaAssets.AsNoTracking()
            .Where(a => ids.Contains(a.Id) && a.ArchivedAtUtc == null)
            .ToListAsync();
        return assets.ToDictionary(a => a.Id,
            a => new MediaInfo($"/media/{a.PublicId}", a.Width, a.Height, a.AltText, a.VariantWidths));
    }

    /// <summary>
    /// Draft preview for the website server only: each area's draft if there is one, otherwise
    /// what is published. Requires a request signed with the shared secret (never a browser).
    /// </summary>
    [HttpGet("preview")]
    public async Task<IActionResult> Preview()
    {
        if (!SiteRevalidator.Verify(site.Value.SharedSecret, Request.Headers[SiteRevalidator.TimestampHeader],
                Request.Headers[SiteRevalidator.SignatureHeader], "", clock.GetUtcNow()))
            return NotFound(); // indistinguishable from "no such endpoint" to anyone else
        var rows = await db.ContentRevisions.AsNoTracking()
            .Where(r => r.State == RevisionState.Published || r.State == RevisionState.Draft)
            .Select(r => new { r.DocumentKey, r.Version, r.State, r.BodyJson }).ToListAsync();
        var chosen = rows.GroupBy(r => r.DocumentKey)
            .Select(g => g.FirstOrDefault(x => x.State == RevisionState.Draft) ?? g.First())
            .ToList();
        var documents = chosen.ToDictionary(r => r.DocumentKey,
            r => new { version = r.Version, body = JsonDocument.Parse(r.BodyJson).RootElement.Clone() });
        return Ok(new { documents, media = await MediaFor(chosen.Select(r => (r.DocumentKey, r.BodyJson))) });
    }
}

/// <summary>Publishing stopped because something isn't ready (shown to Linda as is).</summary>
public sealed class NotReadyToPublishException(string message) : Exception(message);
