using Microsoft.Extensions.Logging;
using MopBoss.Server.Data;
using MopBoss.Server.Notifications;

namespace MopBoss.Server.Tests.Support;

/// <summary>Records notifications instead of sending email; can fail on demand.</summary>
public class FakeNotifier : IQuoteNotifier
{
    private readonly object _gate = new();
    public List<(string Reference, string MessageId)> Sent { get; } = [];

    /// <summary>Thrown by the next calls, in order; when empty, sends succeed.</summary>
    public Queue<Exception> Failures { get; } = new();

    /// <summary>Optional pause inside the send, to observe concurrency or cancellation.</summary>
    public Func<CancellationToken, Task>? During { get; set; }

    public int Calls { get; private set; }

    public async Task<DeliveryResult> NotifyAsync(QuoteRequest request, string messageId, CancellationToken cancellationToken)
    {
        Exception? failure = null;
        lock (_gate)
        {
            Calls++;
            if (Failures.Count > 0) failure = Failures.Dequeue();
        }
        if (During is not null) await During(cancellationToken);
        if (failure is not null) throw failure;
        lock (_gate) Sent.Add((request.Reference, messageId));
        return DeliveryResult.Delivered;
    }
}

/// <summary>A clock tests can move.</summary>
public class MutableClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}

public static class Payloads
{
    /// <summary>The same shape the website's contact form sends.</summary>
    public static object Valid(
        string name = "Dana Smith",
        string? phone = "(513) 555-0100",
        string? email = null,
        string location = "Cincinnati 45202",
        string website = "",
        string? service = "Deep Cleaning",
        string message = "Three bedrooms and two cats. Mornings work best.",
        string serviceKey = "deep",
        string preferredContact = "Call",
        string? frequency = null) => new
        {
            name,
            email,
            phone,
            preferredContact,
            location,
            serviceKey,
            service,
            frequency,
            message,
            website,
            submittedAt = "2026-11-27T12:00:00.000Z",
        };

    public static Quotes.InquiryDto Dto(string name = "Dana Smith", string message = "Three bedrooms and two cats.", string preferredContact = "Call") => new()
    {
        Name = name,
        Phone = "(513) 555-0100",
        PreferredContact = preferredContact,
        Location = "Cincinnati 45202",
        ServiceKey = "deep",
        Service = "Deep Cleaning",
        Message = message,
    };

    /// <summary>An inquiry as the contact form stores it.</summary>
    public static QuoteRequest Quote(string reference = "MB-TEST01") => new()
    {
        Id = Guid.NewGuid(),
        Reference = reference,
        CreatedAtUtc = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero),
        UpdatedAtUtc = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero),
        PayloadHash = new string('0', 64),
        Service = "Deep Cleaning",
        ServiceKey = "deep",
        Name = "Dana Smith",
        Phone = "(513) 555-0100",
        Email = "dana@example.com",
        PreferredContact = "Call",
        Location = "Cincinnati 45202",
        Notes = "Three bedrooms and two cats.",
    };

    /// <summary>An inquiry from the earlier quote form, before contact-first.</summary>
    public static QuoteRequest LegacyQuote(string reference = "MB-LEGACY") => new()
    {
        Id = Guid.NewGuid(),
        Reference = reference,
        CreatedAtUtc = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero),
        UpdatedAtUtc = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero),
        PayloadHash = new string('1', 64),
        Service = "Deep Cleaning",
        Property = "House",
        Bedrooms = 2,
        Bathrooms = 1,
        SquareFeet = "1,000 to 2,000",
        Frequency = "Weekly",
        Name = "Lee Legacy",
        Phone = "(513) 555-0199",
        Zip = "45202",
    };
}

/// <summary>Captures log messages by level.</summary>
public sealed class ListLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message)> Entries { get; } = [];
    public List<string> Errors => Entries.Where(e => e.Level >= LogLevel.Error).Select(e => e.Message).ToList();
    public List<string> Warnings => Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message).ToList();
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception)));
}
