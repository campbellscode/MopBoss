namespace MopBoss.Server.Data;

/// <summary>Where a quote request is in Linda's process. Changed by Linda's team, never by the public API.</summary>
public enum QuoteStatus
{
    New,
    Contacted,
    Quoted,
    Scheduled,
    Completed,
    Cancelled,
}

/// <summary>A quote request submitted through the website.</summary>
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

    /// <summary>The service's name when the request was made (kept even if it is renamed later).</summary>
    public required string Service { get; set; }

    /// <summary>The service's stable id (null for requests stored before ids existed and not matched).</summary>
    public string? ServiceKey { get; set; }
    public required string Property { get; set; }
    public int Bedrooms { get; set; }
    public int Bathrooms { get; set; }
    public required string SquareFeet { get; set; }
    public required string Frequency { get; set; }

    public required string Name { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Zip { get; set; }
    public string? Notes { get; set; }

    // ---- Managed in the Command Center ----
    /// <summary>The price Linda quoted (private; never shown to customers here).</summary>
    public decimal? QuotedPrice { get; set; }
    /// <summary>When a Scheduled job is booked for (UTC).</summary>
    public DateTimeOffset? ScheduledForUtc { get; set; }
    /// <summary>When Linda wants to be reminded to follow up (UTC). Shown on the dashboard when due.</summary>
    public DateTimeOffset? FollowUpDueUtc { get; set; }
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
    FollowUp,
    PriceRecorded,
    AlertRetried,
    AlertHandled,
}

/// <summary>
/// Append-only history of what happened to a request in the Command Center: status changes,
/// private notes, follow-ups, prices and alert actions, each with who and when. Rows are never
/// edited or deleted (the runtime identity can only insert and read them).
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
