using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Data;
using MopBoss.Server.Quotes;

namespace MopBoss.Server.Admin.Requests;

public record RequestListItem(
    string Reference, string Name, string Service, string? Location, string? PreferredContact, string Status,
    DateTimeOffset CreatedAt, string Alert, DateTimeOffset? FollowUpDueAt, DateTimeOffset? WalkthroughAt, DateTimeOffset? ScheduledFor);

public record RequestPage(RequestListItem[] Items, int Total, int Page, int PageSize, Dictionary<string, int> StatusCounts, string[] Services);

public record AlertView(string State, string? Reason, int Attempts, DateTimeOffset? SentAt, DateTimeOffset? NextAttemptAt, bool CanRetry, bool CanMarkHandled);

public record ActivityView(string Id, string Kind, string What, string? Text, string Who, DateTimeOffset At);

/// <summary>What the earlier quote form collected. Null for contact-form inquiries.</summary>
public record EarlierQuoteForm(string? Property, int? Bedrooms, int? Bathrooms, string? SquareFeet, string? Frequency, string? Zip);

public record RequestDetail(
    string Reference, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string Service, string Name, string? Phone, string? Email, string? PreferredContact, string? Location, string? Message,
    string? Frequency, EarlierQuoteForm? EarlierForm,
    decimal? QuotedPrice, DateTimeOffset? WalkthroughAt, string? PropertyAddress, string? InspectionNotes,
    DateTimeOffset? ScheduledFor, string? AppointmentDetails, DateTimeOffset? FollowUpDueAt, string? CancelReason,
    AlertView Alert, ActivityView[] Activity, string Version);

public record StatusChangeRequest(
    [Required] string Status, [Required] string Version,
    [Range(0, 99_999_999)] decimal? Price, DateTimeOffset? ScheduledFor, DateTimeOffset? WalkthroughAt,
    [MaxLength(QuoteLimits.CancelReason)] string? CancelReason);

/// <summary>The job details card: every field is sent; an empty value clears it.</summary>
public record DetailsRequest(
    [Required] string Version,
    [MaxLength(QuoteLimits.PropertyAddress)] string? PropertyAddress,
    DateTimeOffset? WalkthroughAt,
    [MaxLength(QuoteLimits.InspectionNotes)] string? InspectionNotes,
    DateTimeOffset? ScheduledFor,
    [MaxLength(QuoteLimits.AppointmentDetails)] string? AppointmentDetails);

public record NoteRequest([Required, MaxLength(QuoteLimits.ActivityText)] string Text);

public record PriceRequest([Range(0, 99_999_999)] decimal Amount, [Required] string Version);

public record FollowUpRequest([Required] string Method, [Required] string Outcome, DateTimeOffset? NextFollowUp, [Required] string Version);

public record HandledRequest([Required, MaxLength(QuoteLimits.CancelReason)] string How);

/// <summary>
/// Linda's customer inquiries (stored in QuoteRequests). Reads need Requests.View; changes need Requests.Edit; alert actions
/// need Alerts.Resolve. Every change is recorded in QuoteActivity (append-only) with who and
/// when. Edits carry the version the user saw: if someone else changed the request since, the
/// edit is refused (409) rather than overwriting their work.
/// </summary>
[ApiController]
[Route("api/admin/requests")]
[Authorize(Policy = AdminPolicies.Mfa)]
public class RequestsController(MopBossDbContext db, TimeProvider clock, AuditLog audit, ServiceCatalog catalog) : ControllerBase
{
    public const int PageSize = 20;
    public const string Changed = "Someone changed this inquiry while you were looking at it. Reload to see the latest, then try again.";

    public static readonly string[] FollowUpMethods = ["Called", "Texted", "Emailed", "Visited", "Other"];
    public static readonly string[] FollowUpOutcomes =
    [
        "Spoke with them", "Left a voicemail", "No answer", "Arranged a walkthrough", "Sent the quote",
        "They're thinking it over", "Booked the cleaning", "Other",
    ];

    [HttpGet]
    [Authorize(Policy = "perm:" + Permissions.RequestsView)]
    public async Task<RequestPage> List(
        [FromQuery] string? q, [FromQuery] string? status, [FromQuery] string? service,
        [FromQuery] int? days, [FromQuery] int page = 1)
    {
        page = Math.Max(1, page);
        var query = db.QuoteRequests.AsNoTracking().AsQueryable();
        if (days is > 0 and <= 3650) query = query.Where(r => r.CreatedAtUtc >= clock.GetUtcNow().AddDays(-days.Value));
        if (!string.IsNullOrWhiteSpace(service)) query = query.Where(r => r.Service == service);
        query = Search(query, q);

        var counts = await query.GroupBy(r => r.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var statusCounts = Enum.GetValues<QuoteStatus>().ToDictionary(s => s.ToString(), s => counts.FirstOrDefault(c => c.Key == s)?.Count ?? 0);

        if (Enum.TryParse<QuoteStatus>(status, out var st)) query = query.Where(r => r.Status == st);
        var total = await query.CountAsync();
        var rows = await query
            .OrderByDescending(r => r.CreatedAtUtc)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(r => new
            {
                r.Reference,
                r.Name,
                r.Service,
                Location = r.Location ?? r.Zip,
                r.PreferredContact,
                r.Status,
                r.CreatedAtUtc,
                r.FollowUpDueUtc,
                r.WalkthroughAtUtc,
                r.ScheduledForUtc,
                Alert = r.Notification == null ? (NotificationStatus?)null : r.Notification.Status,
            })
            .ToListAsync();

        var services = await db.QuoteRequests.AsNoTracking().Select(r => r.Service).Distinct().OrderBy(s => s).ToListAsync();
        foreach (var current in await catalog.CurrentAsync(HttpContext.RequestAborted))
            if (!services.Contains(current.Name)) services.Add(current.Name);

        return new RequestPage(
            rows.Select(r => new RequestListItem(r.Reference, r.Name, r.Service, r.Location, r.PreferredContact, r.Status.ToString(),
                r.CreatedAtUtc, AlertState(r.Alert), r.FollowUpDueUtc, r.WalkthroughAtUtc, r.ScheduledForUtc)).ToArray(),
            total, page, PageSize, statusCounts, services.Order().ToArray());
    }

    /// <summary>Reference, name, email, city/ZIP, or phone digits (whatever punctuation the customer typed).</summary>
    internal static IQueryable<QuoteRequest> Search(IQueryable<QuoteRequest> query, string? q)
    {
        var text = q?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 100) return query;
        var like = "%" + EscapeLike(text) + "%";
        var digits = new string(text.Where(char.IsDigit).ToArray());
        if (digits.Length >= 3)
        {
            // "5135550142" matches "(513) 555-0142": any characters may sit between the digits.
            var phoneLike = "%" + string.Join("%", digits.ToCharArray()) + "%";
            return query.Where(r => EF.Functions.Like(r.Reference, like, "\\") || EF.Functions.Like(r.Phone!, phoneLike));
        }
        return query.Where(r =>
            EF.Functions.Like(r.Reference, like, "\\") || EF.Functions.Like(r.Name, like, "\\") || EF.Functions.Like(r.Email!, like, "\\")
            || EF.Functions.Like(r.Location!, like, "\\"));
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

    [HttpGet("{reference}")]
    [Authorize(Policy = "perm:" + Permissions.RequestsView)]
    public async Task<ActionResult<RequestDetail>> Get(string reference)
    {
        var r = await db.QuoteRequests.AsNoTracking().Include(x => x.Notification).SingleOrDefaultAsync(x => x.Reference == reference);
        if (r is null) return NotFound();
        var activity = await db.QuoteActivity.AsNoTracking().Where(a => a.QuoteRequestId == r.Id).OrderByDescending(a => a.Id).Take(200).ToListAsync();
        var names = await Names(activity.Select(a => a.ActorUserId));
        return ToDetail(r, activity, names);
    }

    [HttpPost("{reference}/status")]
    [Authorize(Policy = "perm:" + Permissions.RequestsEdit)]
    public async Task<ActionResult<RequestDetail>> ChangeStatus(string reference, StatusChangeRequest body)
    {
        if (int.TryParse(body.Status, out _) || !Enum.TryParse<QuoteStatus>(body.Status, out var next) || !Enum.IsDefined(next))
            return BadRequest(AuthController.Problem400("That isn't one of the inquiry statuses."));
        if (next == QuoteStatus.Cancelled && string.IsNullOrWhiteSpace(body.CancelReason))
            return BadRequest(AuthController.Problem400("Choose a reason for closing or cancelling."));
        return await Edit(reference, body.Version, (r, now) =>
        {
            if (r.Status == next) return null;
            var parts = new List<string>();
            if (next == QuoteStatus.WalkthroughScheduled && body.WalkthroughAt is { } walk)
            {
                r.WalkthroughAtUtc = walk.ToUniversalTime();
                parts.Add($"Walkthrough {When(walk)}");
            }
            if (next == QuoteStatus.Quoted && body.Price is { } price) { r.QuotedPrice = price; parts.Add($"Quoted {Money(price)}"); }
            if (next == QuoteStatus.Scheduled && body.ScheduledFor is { } when)
            {
                r.ScheduledForUtc = when.ToUniversalTime();
                parts.Add($"Cleaning {When(when)}");
            }
            if (next == QuoteStatus.Cancelled) { r.CancelReason = body.CancelReason!.Trim(); parts.Add(r.CancelReason); r.FollowUpDueUtc = null; }
            if (next == QuoteStatus.Completed) r.FollowUpDueUtc = null;
            if (r.Status == QuoteStatus.Cancelled) r.CancelReason = null;
            var activity = new QuoteActivity
            {
                Kind = QuoteActivityKind.StatusChanged,
                FromStatus = r.Status,
                ToStatus = next,
                Text = parts.Count > 0 ? string.Join(" · ", parts) : null,
                Amount = next == QuoteStatus.Quoted ? body.Price : null,
            };
            r.Status = next;
            return activity;
        });
    }

    /// <summary>
    /// Walkthrough date and time, property address, inspection notes and cleaning appointment.
    /// Recorded after Linda has spoken with the customer; never collected by the website.
    /// </summary>
    [HttpPost("{reference}/details")]
    [Authorize(Policy = "perm:" + Permissions.RequestsEdit)]
    public async Task<ActionResult<RequestDetail>> UpdateDetails(string reference, DetailsRequest body)
    {
        if (HasControl(body.PropertyAddress) || HasControl(body.AppointmentDetails) || HasControl(body.InspectionNotes, allowLines: true))
            return BadRequest(AuthController.Problem400("Some of the text contains characters that can't be used."));
        return await Edit(reference, body.Version, (r, _) =>
        {
            var changes = new List<string>();
            var address = Clean(body.PropertyAddress);
            if (address != r.PropertyAddress)
            {
                r.PropertyAddress = address;
                changes.Add(address is null ? "Property address removed" : "Property address recorded");
            }
            var walk = body.WalkthroughAt?.ToUniversalTime();
            if (walk != r.WalkthroughAtUtc)
            {
                r.WalkthroughAtUtc = walk;
                changes.Add(body.WalkthroughAt is { } w ? $"Walkthrough set for {When(w)}" : "Walkthrough time removed");
            }
            var notes = Clean(body.InspectionNotes)?.Replace("\r\n", "\n");
            if (notes != r.InspectionNotes)
            {
                r.InspectionNotes = notes;
                changes.Add(notes is null ? "Inspection notes removed" : "Inspection notes updated");
            }
            var cleaning = body.ScheduledFor?.ToUniversalTime();
            if (cleaning != r.ScheduledForUtc)
            {
                r.ScheduledForUtc = cleaning;
                changes.Add(body.ScheduledFor is { } c ? $"Cleaning set for {When(c)}" : "Cleaning time removed");
            }
            var appointment = Clean(body.AppointmentDetails);
            if (appointment != r.AppointmentDetails)
            {
                r.AppointmentDetails = appointment;
                changes.Add(appointment is null ? "Appointment details removed" : "Appointment details updated");
            }
            return changes.Count == 0 ? null : new QuoteActivity { Kind = QuoteActivityKind.DetailsUpdated, Text = string.Join(" · ", changes) };
        });
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool HasControl(string? value, bool allowLines = false) =>
        value is not null && value.Any(c => char.IsControl(c) && !(allowLines && c is '\n' or '\r' or '\t'));

    /// <summary>"Tue, Dec 8 at 10:00 AM" in the time zone the person picked it in.</summary>
    internal static string When(DateTimeOffset at) => at.ToString("ddd, MMM d 'at' h:mm tt", CultureInfo.InvariantCulture);

    [HttpPost("{reference}/notes")]
    [Authorize(Policy = "perm:" + Permissions.RequestsEdit)]
    public async Task<ActionResult<RequestDetail>> AddNote(string reference, NoteRequest body)
    {
        var text = body.Text.Trim();
        if (text.Length == 0) return BadRequest(AuthController.Problem400("Write something first."));
        var r = await db.QuoteRequests.SingleOrDefaultAsync(x => x.Reference == reference);
        if (r is null) return NotFound();
        // Notes only ever add a row, so they can't overwrite anyone else's work.
        db.QuoteActivity.Add(Stamp(new QuoteActivity { QuoteRequestId = r.Id, Kind = QuoteActivityKind.Note, Text = text }, clock.GetUtcNow()));
        await db.SaveChangesAsync();
        return await Get(reference);
    }

    [HttpPost("{reference}/price")]
    [Authorize(Policy = "perm:" + Permissions.RequestsEdit)]
    public Task<ActionResult<RequestDetail>> RecordPrice(string reference, PriceRequest body) =>
        Edit(reference, body.Version, (r, _) =>
        {
            if (r.QuotedPrice == body.Amount) return null;
            r.QuotedPrice = body.Amount;
            return new QuoteActivity { Kind = QuoteActivityKind.PriceRecorded, Amount = body.Amount, Text = $"Quote recorded: {Money(body.Amount)}" };
        });

    [HttpPost("{reference}/follow-ups")]
    [Authorize(Policy = "perm:" + Permissions.RequestsEdit)]
    public async Task<ActionResult<RequestDetail>> LogFollowUp(string reference, FollowUpRequest body)
    {
        if (!FollowUpMethods.Contains(body.Method) || !FollowUpOutcomes.Contains(body.Outcome))
            return BadRequest(AuthController.Problem400("Choose how you followed up and what happened."));
        if (body.NextFollowUp is { } due && due < clock.GetUtcNow().AddDays(-1))
            return BadRequest(AuthController.Problem400("The reminder date is in the past."));
        return await Edit(reference, body.Version, (r, now) =>
        {
            r.FollowUpDueUtc = body.NextFollowUp?.ToUniversalTime();
            var text = $"{body.Method} · {body.Outcome}" +
                       (body.NextFollowUp is { } next ? $" · Follow up {next.ToString("ddd, MMM d", CultureInfo.InvariantCulture)}" : "");
            var followUp = new QuoteActivity { Kind = QuoteActivityKind.FollowUp, Text = text };
            if (r.Status != QuoteStatus.New) return followUp;
            // First contact moves a new inquiry on, recorded as its own history entry.
            db.QuoteActivity.Add(Stamp(new QuoteActivity
            {
                QuoteRequestId = r.Id,
                Kind = QuoteActivityKind.StatusChanged,
                FromStatus = QuoteStatus.New,
                ToStatus = QuoteStatus.Contacted,
            }, now));
            r.Status = QuoteStatus.Contacted;
            return followUp;
        });
    }

    [HttpPost("{reference}/alert/retry")]
    [Authorize(Policy = "perm:" + Permissions.AlertsResolve)]
    public Task<ActionResult<RequestDetail>> RetryAlert(string reference) =>
        AlertAction(reference, "alert.retry", (n, now) =>
        {
            // Same rules as database/operations-recovery.sql "retry-one": Failed only, and
            // always to the configured request-alert address (this endpoint takes no recipient).
            n.Status = NotificationStatus.Pending;
            n.Attempts = 0;
            n.NextAttemptAtUtc = now;
            n.LockToken = null;
            n.LockedUntilUtc = null;
            n.LastError = null;
            return new QuoteActivity { Kind = QuoteActivityKind.AlertRetried, Text = "Asked to send the email again" };
        });

    [HttpPost("{reference}/alert/handled")]
    [Authorize(Policy = "perm:" + Permissions.AlertsResolve)]
    public Task<ActionResult<RequestDetail>> MarkAlertHandled(string reference, HandledRequest body) =>
        AlertAction(reference, "alert.handled", (n, _) =>
        {
            n.Status = NotificationStatus.HandledManually;
            return new QuoteActivity { Kind = QuoteActivityKind.AlertHandled, Text = $"Handled another way: {body.How.Trim()}" };
        });

    // ------------------------------------------------------------------ internals
    private delegate QuoteActivity? Change(QuoteRequest request, DateTimeOffset now);

    /// <summary>One transaction: version check, change, history entry. Refuses stale edits with 409.</summary>
    private async Task<ActionResult<RequestDetail>> Edit(string reference, string version, Change change)
    {
        if (!TryVersion(version, out var expected)) return BadRequest(AuthController.Problem400("Reload the page and try again."));
        var r = await db.QuoteRequests.SingleOrDefaultAsync(x => x.Reference == reference);
        if (r is null) return NotFound();
        if (!r.RowVersion.SequenceEqual(expected)) return Conflict(Problem409());
        db.Entry(r).Property(x => x.RowVersion).OriginalValue = expected; // the UPDATE checks the version the user saw

        var now = clock.GetUtcNow();
        var activity = change(r, now);
        if (activity is null) return await Get(reference); // nothing changed
        r.UpdatedAtUtc = now;
        activity.QuoteRequestId = r.Id;
        db.QuoteActivity.Add(Stamp(activity, now));
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(Problem409());
        }
        return await Get(reference);
    }

    private async Task<ActionResult<RequestDetail>> AlertAction(string reference, string auditAction,
        Func<NotificationOutbox, DateTimeOffset, QuoteActivity> change)
    {
        var r = await db.QuoteRequests.Include(x => x.Notification).SingleOrDefaultAsync(x => x.Reference == reference);
        if (r is null) return NotFound();
        if (r.Notification is not { Status: NotificationStatus.Failed } n)
            return Conflict(new ProblemDetails { Status = 409, Title = "Already sorted", Detail = "This alert doesn't need attention any more." });

        var now = clock.GetUtcNow();
        var activity = change(n, now);
        n.UpdatedAtUtc = now;
        n.ConcurrencyStamp = Guid.NewGuid(); // the worker uses the same token: concurrent changes can't both apply
        activity.QuoteRequestId = r.Id;
        db.QuoteActivity.Add(Stamp(activity, now));
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails { Status = 409, Title = "Already changing", Detail = "This alert was just changed. Reload to see where it stands." });
        }
        await audit.WriteAsync(auditAction, true, targetType: "QuoteRequest", targetId: r.Reference);
        return await Get(reference);
    }

    private QuoteActivity Stamp(QuoteActivity a, DateTimeOffset now)
    {
        a.CreatedAtUtc = now;
        a.ActorUserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        return a;
    }

    private async Task<Dictionary<Guid, string>> Names(IEnumerable<Guid?> ids)
    {
        var set = ids.Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToList();
        return set.Count == 0 ? [] : await db.Users.Where(u => set.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
    }

    internal static RequestDetail ToDetail(QuoteRequest r, List<QuoteActivity> activity, Dictionary<Guid, string> names)
    {
        var n = r.Notification;
        var history = activity.Select(a => new ActivityView(
                $"a{a.Id}", a.Kind.ToString(), Describe(a), a.Kind == QuoteActivityKind.Note ? a.Text : null,
                a.ActorUserId is { } id && names.TryGetValue(id, out var who) ? who : "Someone", a.CreatedAtUtc))
            .ToList();
        // System events come from the request and its alert, not from stored history.
        if (n?.SentAtUtc is { } sent) history.Add(new ActivityView("sent", "System", "Inquiry emailed to you", null, "Website", sent));
        if (n?.Status == NotificationStatus.Failed) history.Add(new ActivityView("failed", "System", $"Couldn't email this inquiry to you after {n.Attempts} tries", null, "Website", n.UpdatedAtUtc));
        history.Add(new ActivityView("received", "System",
            r.Property is null ? "Inquiry received from the website" : "Quote request received through the earlier website form",
            null, "Website", r.CreatedAtUtc));

        // The contact form asks "How often?" too, so only property or size marks the earlier quote form.
        var earlier = r.Property is null && r.SquareFeet is null
            ? null
            : new EarlierQuoteForm(r.Property, r.Bedrooms, r.Bathrooms, r.SquareFeet, r.Frequency, r.Zip);
        return new RequestDetail(
            r.Reference, r.Status.ToString(), r.CreatedAtUtc, r.UpdatedAtUtc,
            r.Service, r.Name, r.Phone, r.Email, r.PreferredContact, r.Location ?? r.Zip, r.Notes,
            earlier is null ? r.Frequency : null, earlier,
            r.QuotedPrice, r.WalkthroughAtUtc, r.PropertyAddress, r.InspectionNotes,
            r.ScheduledForUtc, r.AppointmentDetails, r.FollowUpDueUtc, r.CancelReason,
            Alert(n), history.OrderByDescending(h => h.At).ToArray(), Convert.ToBase64String(r.RowVersion));
    }

    internal static AlertView Alert(NotificationOutbox? n) => n is null
        ? new AlertView("none", null, 0, null, null, false, false)
        : new AlertView(AlertState(n.Status), n.Status == NotificationStatus.Failed ? AlertReasons.Describe(n.LastError) : null,
            n.Attempts, n.SentAtUtc, n.Status == NotificationStatus.Pending ? n.NextAttemptAtUtc : null,
            n.Status == NotificationStatus.Failed, n.Status == NotificationStatus.Failed);

    internal static string AlertState(NotificationStatus? s) => s switch
    {
        NotificationStatus.Sent => "sent",
        NotificationStatus.Pending => "pending",
        NotificationStatus.Failed => "failed",
        NotificationStatus.HandledManually => "handled",
        NotificationStatus.Suppressed => "suppressed",
        _ => "none",
    };

    private static string Describe(QuoteActivity a) => a.Kind switch
    {
        QuoteActivityKind.StatusChanged => $"Moved from {StatusLabel(a.FromStatus)} to {StatusLabel(a.ToStatus)}" + (a.Text is null ? "" : $" · {a.Text}"),
        QuoteActivityKind.Note => "Private note",
        QuoteActivityKind.FollowUp => a.Text is null ? "Contact logged" : $"Contact: {a.Text}",
        QuoteActivityKind.PriceRecorded => a.Text ?? "Quote recorded",
        QuoteActivityKind.DetailsUpdated => a.Text ?? "Job details updated",
        QuoteActivityKind.AlertRetried => "Asked to email this inquiry again",
        QuoteActivityKind.AlertHandled => a.Text ?? "Alert handled another way",
        _ => a.Kind.ToString(),
    };

    internal static string StatusLabel(QuoteStatus? status) => status is { } st ? InquiryStatuses.Label(st) : "unknown";

    internal static string Money(decimal amount) => amount.ToString("C", CultureInfo.GetCultureInfo("en-US"));

    private static bool TryVersion(string version, out byte[] bytes)
    {
        try { bytes = Convert.FromBase64String(version); return bytes.Length == 8; }
        catch (FormatException) { bytes = []; return false; }
    }

    private static ProblemDetails Problem409() => new() { Status = 409, Title = "Changed elsewhere", Detail = Changed };
}

/// <summary>Turns stored delivery error codes into sentences Linda can act on. Never exposes raw details.</summary>
public static class AlertReasons
{
    public static string Describe(string? code)
    {
        if (string.IsNullOrEmpty(code)) return "The email couldn't be sent.";
        if (code == "Legacy") return "This inquiry came in before alerts were tracked and was never emailed.";
        if (code == "Authentication") return "The email service didn't accept the sign-in details, so the email settings need attention.";
        if (code is "Timeout" or "DeliveryDeadline") return "The email service took too long to answer.";
        if (code is "NotConnected" or "IO" or "SmtpProtocol" || code.StartsWith("Socket:", StringComparison.Ordinal))
            return "We couldn't connect to the email service.";
        if (code.StartsWith("SmtpCommand:", StringComparison.Ordinal))
        {
            if (code.Contains("RecipientNotAccepted", StringComparison.Ordinal))
                return "The email service wouldn't deliver to your inquiry-alert address. The address in the server settings needs checking.";
            if (code.Contains("SenderNotAccepted", StringComparison.Ordinal)) return "The email service refused the sending address.";
            var status = code.Split(':').LastOrDefault();
            return status is { Length: 3 } && status[0] == '4'
                ? "The email service was busy and asked us to try again later."
                : "The email service refused the message.";
        }
        return "The email couldn't be sent.";
    }
}
