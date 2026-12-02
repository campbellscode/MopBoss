namespace MopBoss.Server.Data;

/// <summary>
/// Where a customer inquiry is in Linda's process. Changed by Linda's team, never by the public
/// API. The stored names predate the contact-first website and are kept so history keeps its
/// original values: Quoted is "Quote provided" (after a walkthrough), Scheduled is "Cleaning
/// scheduled" and Cancelled is "Closed or cancelled". See <see cref="InquiryStatuses.Label"/>.
/// </summary>
public enum QuoteStatus
{
    New,
    Contacted,
    Quoted,
    Scheduled,
    Completed,
    Cancelled,
    WalkthroughScheduled,
    WalkthroughCompleted,
}

/// <summary>The inquiry workflow in order, and the words Linda sees for each status.</summary>
public static class InquiryStatuses
{
    /// <summary>New inquiry → … → Completed. Cancelled ("Closed or cancelled") sits outside the order.</summary>
    public static readonly QuoteStatus[] Workflow =
    [
        QuoteStatus.New, QuoteStatus.Contacted, QuoteStatus.WalkthroughScheduled, QuoteStatus.WalkthroughCompleted,
        QuoteStatus.Quoted, QuoteStatus.Scheduled, QuoteStatus.Completed,
    ];

    /// <summary>Statuses that still need Linda (not completed, closed or cancelled).</summary>
    public static readonly QuoteStatus[] Open =
    [
        QuoteStatus.New, QuoteStatus.Contacted, QuoteStatus.WalkthroughScheduled, QuoteStatus.WalkthroughCompleted,
        QuoteStatus.Quoted, QuoteStatus.Scheduled,
    ];

    public static string Label(QuoteStatus status) => status switch
    {
        QuoteStatus.New => "New inquiry",
        QuoteStatus.Contacted => "Contacted",
        QuoteStatus.WalkthroughScheduled => "Walkthrough scheduled",
        QuoteStatus.WalkthroughCompleted => "Walkthrough completed",
        QuoteStatus.Quoted => "Quote provided",
        QuoteStatus.Scheduled => "Cleaning scheduled",
        QuoteStatus.Completed => "Completed",
        QuoteStatus.Cancelled => "Closed or cancelled",
        _ => status.ToString(),
    };
}

/// <summary>How the customer would like Linda to get in touch.</summary>
public static class ContactMethods
{
    public const string Call = "Call";
    public const string Text = "Text";
    public const string Email = "Email";
    public static readonly string[] All = [Call, Text, Email];
}

/// <summary>
/// A customer inquiry sent through the website's contact form. The table keeps its original
/// name (QuoteRequests) and every column of the earlier quote form, so inquiries received
/// before the contact-first website keep their original details (property, size, frequency).
/// </summary>
public class QuoteRequest
{
    public Guid Id { get; set; }

    /// <summary>Short customer-facing reference, e.g. MB-7K3Q9X. Unique.</summary>
    public required string Reference { get; set; }

    public QuoteStatus Status { get; set; } = QuoteStatus.New;

    /// <summary>When the server stored the request (UTC).</summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>Last change to this row (UTC).</summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>SHA-256 of the normalised request, to recognise replays and accidental resubmits.</summary>
    public required string PayloadHash { get; set; }

    /// <summary>The service's name when the inquiry was sent (kept even if it is renamed later).</summary>
    public required string Service { get; set; }

    /// <summary>The service's stable id ("not-sure" for Other / Not sure; null for old unmatched rows).</summary>
    public string? ServiceKey { get; set; }

    public required string Name { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }

    /// <summary>Call, Text or Email (null for requests sent through the earlier quote form).</summary>
    public string? PreferredContact { get; set; }

    /// <summary>City or ZIP code as the customer typed it (contact form).</summary>
    public string? Location { get; set; }

    /// <summary>ZIP code from the earlier quote form. New inquiries use <see cref="Location"/>.</summary>
    public string? Zip { get; set; }

    /// <summary>The customer's message (contact form) or notes (earlier quote form).</summary>
    public string? Notes { get; set; }

    // ---- Earlier quote form only (null for contact-form inquiries) ----
    public string? Property { get; set; }
    public int? Bedrooms { get; set; }
    public int? Bathrooms { get; set; }
    public string? SquareFeet { get; set; }
    public string? Frequency { get; set; }

    // ---- Managed in the Command Center (private; never shown to customers) ----
    /// <summary>The price Linda quoted after the walkthrough.</summary>
    public decimal? QuotedPrice { get; set; }
    /// <summary>When the walkthrough is (UTC).</summary>
    public DateTimeOffset? WalkthroughAtUtc { get; set; }
    /// <summary>The property's address, recorded once Linda has spoken with the customer.</summary>
    public string? PropertyAddress { get; set; }
    /// <summary>What Linda found on the walkthrough.</summary>
    public string? InspectionNotes { get; set; }
    /// <summary>When the cleaning is booked for (UTC).</summary>
    public DateTimeOffset? ScheduledForUtc { get; set; }
    /// <summary>Anything else about the cleaning appointment (crew, access, duration...).</summary>
    public string? AppointmentDetails { get; set; }
    /// <summary>When Linda wants to be reminded to follow up (UTC). Shown on the dashboard when due.</summary>
    public DateTimeOffset? FollowUpDueUtc { get; set; }
    /// <summary>Why the inquiry was closed or cancelled.</summary>
    public string? CancelReason { get; set; }
    /// <summary>Optimistic concurrency: an edit based on an older copy is refused, never silently applied.</summary>
    public byte[] RowVersion { get; set; } = [];
    public List<QuoteActivity> Activity { get; set; } = [];

    public NotificationOutbox? Notification { get; set; }

    public List<IdempotencyKey> IdempotencyKeys { get; set; } = [];
}

public enum QuoteActivityKind
{
    StatusChanged,
    Note,
    /// <summary>A contact with the customer (call, text, email, visit) and what came of it.</summary>
    FollowUp,
    PriceRecorded,
    AlertRetried,
    AlertHandled,
    /// <summary>Walkthrough, address, inspection notes or appointment details changed.</summary>
    DetailsUpdated,
}

/// <summary>
/// Append-only history of what happened to an inquiry in the Command Center: status changes,
/// private notes, contact history, prices, job details and alert actions, each with who and
/// when. Rows are never edited or deleted (the runtime identity can only insert and read them).
/// </summary>
public class QuoteActivity
{
    public long Id { get; set; }
    public Guid QuoteRequestId { get; set; }
    public QuoteRequest? QuoteRequest { get; set; }
    public QuoteActivityKind Kind { get; set; }
    public QuoteStatus? FromStatus { get; set; }
    public QuoteStatus? ToStatus { get; set; }
    public string? Text { get; set; }
    public decimal? Amount { get; set; }
    public Guid? ActorUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
