namespace MopBoss.Server.Data;

/// <summary>Where a job application is in Linda's process. Changed in the Command Center only.</summary>
public enum ApplicationStatus
{
    New,
    Contacted,
    Hired,
    NotAFit,
}

public static class ApplicationStatuses
{
    public static string Label(ApplicationStatus status) => status switch
    {
        ApplicationStatus.New => "New",
        ApplicationStatus.Contacted => "Contacted",
        ApplicationStatus.Hired => "Hired",
        ApplicationStatus.NotAFit => "Not a fit",
        _ => status.ToString(),
    };
}

/// <summary>
/// Someone applying to work for Mop Boss, from the website's "Work with us" page. Kept for
/// <see cref="RetentionDays"/> days and then deleted automatically (applicants' details are
/// personal data and are not needed once Linda has decided). Linda can delete one sooner.
///
/// Delivery of Linda's email is tracked on the row itself (not in NotificationOutbox, which
/// belongs to customer inquiries) and retried by the notification worker.
/// </summary>
public class JobApplication
{
    public const int RetentionDays = 183;

    public Guid Id { get; set; }

    /// <summary>Shown to the applicant and in the Command Center, e.g. AP-7K3Q9X.</summary>
    public required string Reference { get; set; }

    /// <summary>The browser's Idempotency-Key: a retry of the same send stores nothing new.</summary>
    public Guid IdempotencyKey { get; set; }

    /// <summary>SHA-256 of the normalised application, for replays and resubmits.</summary>
    public required string PayloadHash { get; set; }

    public ApplicationStatus Status { get; set; } = ApplicationStatus.New;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public required string Name { get; set; }
    public required string Phone { get; set; }
    public string? Email { get; set; }
    /// <summary>Call, Text or Email.</summary>
    public required string PreferredContact { get; set; }
    /// <summary>City or ZIP code.</summary>
    public required string Location { get; set; }
    /// <summary>One of <see cref="Applications.ApplicationDto.Availabilities"/>.</summary>
    public required string Availability { get; set; }
    /// <summary>One of <see cref="Applications.ApplicationDto.ExperienceLevels"/>.</summary>
    public required string Experience { get; set; }
    public bool HasTransportation { get; set; }
    /// <summary>"Tell Linda about yourself."</summary>
    public required string About { get; set; }

    // Linda's email about this application.
    public NotificationStatus EmailStatus { get; set; } = NotificationStatus.Pending;
    public int EmailAttempts { get; set; }
    public DateTimeOffset NextEmailAtUtc { get; set; }
    /// <summary>While set and in the future, one worker owns the delivery.</summary>
    public DateTimeOffset? EmailLockedUntilUtc { get; set; }
    public DateTimeOffset? EmailSentAtUtc { get; set; }
    /// <summary>Exception type and SMTP code only, never message text.</summary>
    public string? EmailError { get; set; }

    public byte[] RowVersion { get; set; } = [];

    /// <summary>Stable Message-ID, so a resend carries the same header.</summary>
    public string MessageId => $"<application-{Id:N}@notifications.mopboss>";
}
