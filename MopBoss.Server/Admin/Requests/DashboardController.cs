using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Data;

namespace MopBoss.Server.Admin.Requests;

public record FollowUpDue(string Reference, string Name, DateTimeOffset DueAt, string? LastFollowUp);
public record RecentEvent(string Reference, string What, DateTimeOffset At);
/// <summary>A walkthrough or cleaning on the calendar. Kind is "walkthrough" or "cleaning".</summary>
public record UpcomingVisit(string Reference, string Name, string Kind, DateTimeOffset At, string? Address);
public record Dashboard(
    Dictionary<string, int> Open, int CompletedLast30Days, int CompletedTotal,
    int NewCount, DateTimeOffset? OldestNewAt, FollowUpDue[] FollowUpsDue, UpcomingVisit[] Upcoming,
    Dictionary<string, int> Alerts, string[] AlertsNeedingAttention, RecentEvent[] Recent);

public record AlertListItem(string Reference, string Name, DateTimeOffset ReceivedAt, string State, string? Reason, int Attempts,
    DateTimeOffset? SentAt, DateTimeOffset? NextAttemptAt, string? HandledHow);

/// <summary>Everything the dashboard shows, counted from real records. No estimates, no revenue.</summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = AdminPolicies.Mfa)]
public class DashboardController(MopBossDbContext db, TimeProvider clock) : ControllerBase
{
    /// <param name="dueBefore">End of "today" in the viewer's time zone; follow-ups due by then are listed.</param>
    [HttpGet("dashboard")]
    [Authorize(Policy = "perm:" + Permissions.RequestsView)]
    public async Task<Dashboard> Get([FromQuery] DateTimeOffset? dueBefore)
    {
        var now = clock.GetUtcNow();
        var due = dueBefore ?? now;
        if (due > now.AddDays(2)) due = now.AddDays(2);

        var byStatus = await db.QuoteRequests.AsNoTracking().GroupBy(r => r.Status)
            .Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        int Count(QuoteStatus s) => byStatus.FirstOrDefault(x => x.Key == s)?.Count ?? 0;

        // "Completed in the last 30 days" counts only completions recorded in the Command Center.
        var since = now.AddDays(-30);
        var completedRecently = await db.QuoteActivity.AsNoTracking()
            .Where(a => a.Kind == QuoteActivityKind.StatusChanged && a.ToStatus == QuoteStatus.Completed && a.CreatedAtUtc >= since
                        && a.QuoteRequest!.Status == QuoteStatus.Completed)
            .Select(a => a.QuoteRequestId).Distinct().CountAsync();

        var oldestNew = await db.QuoteRequests.AsNoTracking().Where(r => r.Status == QuoteStatus.New)
            .OrderBy(r => r.CreatedAtUtc).Select(r => (DateTimeOffset?)r.CreatedAtUtc).FirstOrDefaultAsync();

        var followUps = await db.QuoteRequests.AsNoTracking()
            .Where(r => r.FollowUpDueUtc != null && r.FollowUpDueUtc <= due
                        && r.Status != QuoteStatus.Completed && r.Status != QuoteStatus.Cancelled)
            .OrderBy(r => r.FollowUpDueUtc).Take(10)
            .Select(r => new
            {
                r.Reference,
                r.Name,
                Due = r.FollowUpDueUtc!.Value,
                Last = r.Activity.Where(a => a.Kind == QuoteActivityKind.FollowUp).OrderByDescending(a => a.Id).Select(a => a.Text).FirstOrDefault(),
            }).ToListAsync();

        // Walkthroughs and cleanings from the start of today (a day back) for the next two weeks.
        var from = now.AddDays(-1);
        var until = now.AddDays(14);
        var walkthroughs = await db.QuoteRequests.AsNoTracking()
            .Where(r => r.Status == QuoteStatus.WalkthroughScheduled && r.WalkthroughAtUtc >= from && r.WalkthroughAtUtc <= until)
            .Select(r => new UpcomingVisit(r.Reference, r.Name, "walkthrough", r.WalkthroughAtUtc!.Value, r.PropertyAddress))
            .ToListAsync();
        var cleanings = await db.QuoteRequests.AsNoTracking()
            .Where(r => r.Status == QuoteStatus.Scheduled && r.ScheduledForUtc >= from && r.ScheduledForUtc <= until)
            .Select(r => new UpcomingVisit(r.Reference, r.Name, "cleaning", r.ScheduledForUtc!.Value, r.PropertyAddress))
            .ToListAsync();
        var upcoming = walkthroughs.Concat(cleanings).OrderBy(v => v.At).Take(10).ToArray();

        var alerts = await db.NotificationOutbox.AsNoTracking().GroupBy(n => n.Status)
            .Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var attention = await db.NotificationOutbox.AsNoTracking().Where(n => n.Status == NotificationStatus.Failed)
            .OrderBy(n => n.CreatedAtUtc).Take(20).Select(n => n.QuoteRequest!.Reference).ToListAsync();

        var received = await db.QuoteRequests.AsNoTracking().OrderByDescending(r => r.CreatedAtUtc).Take(8)
            .Select(r => new RecentEvent(r.Reference, r.Name + " got in touch about " + r.Service, r.CreatedAtUtc)).ToListAsync();
        var changes = await db.QuoteActivity.AsNoTracking().OrderByDescending(a => a.Id).Take(8)
            .Select(a => new { a.QuoteRequest!.Reference, a.QuoteRequest.Name, a.Kind, a.ToStatus, a.Amount, a.CreatedAtUtc }).ToListAsync();
        var recent = received
            .Concat(changes.Select(c => new RecentEvent(c.Reference, c.Kind switch
            {
                QuoteActivityKind.StatusChanged => $"{c.Name} moved to {RequestsController.StatusLabel(c.ToStatus).ToLowerInvariant()}",
                QuoteActivityKind.Note => $"Note added for {c.Name}",
                QuoteActivityKind.FollowUp => $"Contact logged with {c.Name}",
                QuoteActivityKind.PriceRecorded => $"Quote recorded for {c.Name}" + (c.Amount is { } a ? $": {RequestsController.Money(a)}" : ""),
                QuoteActivityKind.DetailsUpdated => $"Job details updated for {c.Name}",
                QuoteActivityKind.AlertRetried => $"Asked to email {c.Name}'s inquiry again",
                QuoteActivityKind.AlertHandled => $"{c.Name}'s alert handled another way",
                _ => c.Name,
            }, c.CreatedAtUtc)))
            .OrderByDescending(e => e.At).Take(8).ToArray();

        return new Dashboard(
            InquiryStatuses.Open.ToDictionary(st => st.ToString(), Count),
            completedRecently, Count(QuoteStatus.Completed),
            Count(QuoteStatus.New), oldestNew,
            followUps.Select(f => new FollowUpDue(f.Reference, f.Name, f.Due, f.Last)).ToArray(),
            upcoming,
            new Dictionary<string, int>
            {
                ["sent"] = alerts.FirstOrDefault(a => a.Key == NotificationStatus.Sent)?.Count ?? 0,
                ["pending"] = alerts.FirstOrDefault(a => a.Key == NotificationStatus.Pending)?.Count ?? 0,
                ["failed"] = alerts.FirstOrDefault(a => a.Key == NotificationStatus.Failed)?.Count ?? 0,
                ["handled"] = alerts.FirstOrDefault(a => a.Key == NotificationStatus.HandledManually)?.Count ?? 0,
            },
            attention.ToArray(), recent);
    }

    /// <summary>Inquiry alerts by state: failed (needs you), pending, sent, handled.</summary>
    [HttpGet("alerts")]
    [Authorize(Policy = "perm:" + Permissions.RequestsView)]
    public async Task<AlertListItem[]> Alerts([FromQuery] string state = "failed")
    {
        var status = state switch
        {
            "pending" => NotificationStatus.Pending,
            "sent" => NotificationStatus.Sent,
            "handled" => NotificationStatus.HandledManually,
            _ => NotificationStatus.Failed,
        };
        var rows = await db.NotificationOutbox.AsNoTracking().Where(n => n.Status == status)
            .OrderByDescending(n => n.CreatedAtUtc).Take(100)
            .Select(n => new
            {
                n.QuoteRequest!.Reference,
                n.QuoteRequest.Name,
                n.QuoteRequest.CreatedAtUtc,
                n.Status,
                n.LastError,
                n.Attempts,
                n.SentAtUtc,
                n.NextAttemptAtUtc,
                Handled = n.QuoteRequest.Activity.Where(a => a.Kind == QuoteActivityKind.AlertHandled).OrderByDescending(a => a.Id).Select(a => a.Text).FirstOrDefault(),
            }).ToListAsync();
        return rows.Select(r => new AlertListItem(r.Reference, r.Name, r.CreatedAtUtc, RequestsController.AlertState(r.Status),
            r.Status == NotificationStatus.Failed ? AlertReasons.Describe(r.LastError) : null, r.Attempts, r.SentAtUtc,
            r.Status == NotificationStatus.Pending ? r.NextAttemptAtUtc : null, r.Handled)).ToArray();
    }
}
