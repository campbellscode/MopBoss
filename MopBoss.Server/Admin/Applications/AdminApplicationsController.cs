using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Data;

namespace MopBoss.Server.Admin.Applications;

public record ApplicationListItem(
    string Reference, string Name, string Location, string Availability, string Status, DateTimeOffset CreatedAt);

public record ApplicationDetail(
    string Reference, string Status, DateTimeOffset CreatedAt, DateTimeOffset DeleteAfter,
    string Name, string Phone, string? Email, string PreferredContact, string Location,
    string Availability, string Experience, bool HasTransportation, string About,
    string EmailState, DateTimeOffset? EmailedAt);

public record ApplicationStatusRequest(string Status);

/// <summary>Job applications in the Command Center: newest first, status, delete.</summary>
[ApiController]
[Route("api/admin/applications")]
[Authorize(Policy = AdminPolicies.Mfa)]
[Authorize(Policy = "perm:" + Permissions.ApplicationsManage)]
public class AdminApplicationsController(MopBossDbContext db, TimeProvider clock, AuditLog audit) : ControllerBase
{
    public static readonly string[] StatusOrder = ["New", "Contacted", "Hired", "NotAFit"];

    [HttpGet]
    public async Task<ApplicationListItem[]> List(CancellationToken ct) =>
        (await db.JobApplications.AsNoTracking()
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(500) // six months of applications for a small business is far below this
            .Select(a => new { a.Reference, a.Name, a.Location, a.Availability, a.Status, a.CreatedAtUtc })
            .ToListAsync(ct))
        .Select(a => new ApplicationListItem(a.Reference, a.Name, a.Location, a.Availability, a.Status.ToString(), a.CreatedAtUtc))
        .ToArray();

    [HttpGet("{reference}")]
    public async Task<ActionResult<ApplicationDetail>> Get(string reference, CancellationToken ct)
    {
        var a = await db.JobApplications.AsNoTracking().SingleOrDefaultAsync(x => x.Reference == reference, ct);
        if (a is null) return NotFound();
        return new ApplicationDetail(
            a.Reference, a.Status.ToString(), a.CreatedAtUtc, a.CreatedAtUtc.AddDays(JobApplication.RetentionDays),
            a.Name, a.Phone, a.Email, a.PreferredContact, a.Location, a.Availability, a.Experience, a.HasTransportation, a.About,
            EmailState(a.EmailStatus), a.EmailSentAtUtc);
    }

    [HttpPost("{reference}/status")]
    public async Task<ActionResult<ApplicationDetail>> ChangeStatus(string reference, ApplicationStatusRequest body, CancellationToken ct)
    {
        if (int.TryParse(body.Status, out _) || !Enum.TryParse<ApplicationStatus>(body.Status, out var next) || !Enum.IsDefined(next))
            return BadRequest(AuthController.Problem400("That isn't one of the application statuses."));
        var now = clock.GetUtcNow();
        var changed = await db.JobApplications.Where(a => a.Reference == reference)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, next).SetProperty(a => a.UpdatedAtUtc, now), ct);
        if (changed == 0) return NotFound();
        await audit.WriteAsync("application.status", true, targetType: "JobApplication", targetId: reference,
            summary: ApplicationStatuses.Label(next));
        return await Get(reference, ct);
    }

    /// <summary>Deletes the application for good (applicants may ask, or Linda has decided).</summary>
    [HttpDelete("{reference}")]
    public async Task<IActionResult> Delete(string reference, CancellationToken ct)
    {
        var deleted = await db.JobApplications.Where(a => a.Reference == reference).ExecuteDeleteAsync(ct);
        if (deleted == 0) return NotFound();
        await audit.WriteAsync("application.deleted", true, targetType: "JobApplication", targetId: reference);
        return NoContent();
    }

    private static string EmailState(NotificationStatus s) => s switch
    {
        NotificationStatus.Sent => "sent",
        NotificationStatus.Pending => "pending",
        NotificationStatus.Failed => "failed",
        NotificationStatus.Suppressed => "suppressed",
        _ => "handled",
    };
}
