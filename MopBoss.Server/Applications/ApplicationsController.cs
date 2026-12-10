using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Data;
using MopBoss.Server.Quotes;

namespace MopBoss.Server.Applications;

/// <summary>
/// The website's job application form. Stores the application and leaves Linda's email to the
/// notification worker (202 means stored, not emailed). There is no public way to read or
/// change applications.
/// </summary>
[ApiController]
[Route("api/applications")]
public class ApplicationsController(MopBossDbContext db, TimeProvider clock, ILogger<ApplicationsController> logger)
    : ControllerBase
{
    public record ApplicationAccepted(string Reference);

    /// <summary>The same details sent again within this window are the same application.</summary>
    public static readonly TimeSpan ResubmitWindow = TimeSpan.FromHours(24);

    [HttpPost]
    [EnableRateLimiting(RateLimits.InquiryPolicy)]
    [RequestSizeLimit(InquiriesController.MaxBodyBytes)]
    [ProducesResponseType<ApplicationAccepted>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApplicationAccepted>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create(
        [FromBody] ApplicationDto dto,
        [FromHeader(Name = InquiriesController.IdempotencyHeader)] string? idempotencyKey,
        CancellationToken ct)
    {
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Missing Idempotency-Key",
                detail: "Send a new UUID in the Idempotency-Key header for each request, and reuse it when retrying.");

        // Honeypot: look successful so bots learn nothing, but store and send nothing.
        if (dto.IsLikelyBot)
        {
            logger.LogInformation("Dropped a job application that filled the honeypot field.");
            return StatusCode(StatusCodes.Status202Accepted, new ApplicationAccepted(QuoteReference.Create("AP")));
        }

        var hash = dto.ComputeHash();
        if (await ExistingAsync(key, hash, ct) is { } earlier) return earlier;

        var now = clock.GetUtcNow();
        for (var attempt = 0; ; attempt++)
        {
            var application = new JobApplication
            {
                Id = Guid.NewGuid(),
                Reference = QuoteReference.Create("AP"),
                IdempotencyKey = key,
                PayloadHash = hash,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                Name = dto.Name.Trim(),
                Phone = dto.Phone.Trim(),
                Email = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim(),
                PreferredContact = dto.PreferredContact,
                Location = dto.Location.Trim(),
                Availability = dto.Availability,
                Experience = dto.Experience,
                HasTransportation = dto.HasTransportation == true,
                About = dto.About.Trim(),
                NextEmailAtUtc = now,
            };
            db.JobApplications.Add(application);
            try
            {
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Stored job application {Reference}.", application.Reference);
                return StatusCode(StatusCodes.Status202Accepted, new ApplicationAccepted(application.Reference));
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex, "IX_JobApplications_IdempotencyKey"))
            {
                // A concurrent retry with the same key won the race.
                db.ChangeTracker.Clear();
                if (await ExistingAsync(key, hash, ct) is { } replay) return replay;
                throw;
            }
            catch (DbUpdateException ex) when (attempt < 3 && IsUniqueViolation(ex, "IX_JobApplications_Reference"))
            {
                db.ChangeTracker.Clear(); // reference collision: draw a new one
            }
        }
    }

    /// <summary>A replay of this key, a reused key, or the same details sent again recently.</summary>
    private async Task<IActionResult?> ExistingAsync(Guid key, string hash, CancellationToken ct)
    {
        var byKey = await db.JobApplications.AsNoTracking()
            .Where(a => a.IdempotencyKey == key)
            .Select(a => new { a.Reference, a.PayloadHash })
            .FirstOrDefaultAsync(ct);
        if (byKey is not null)
            return byKey.PayloadHash == hash
                ? Ok(new ApplicationAccepted(byKey.Reference))
                : Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "Idempotency-Key reused",
                    detail: "This Idempotency-Key was already used for a different request.");

        var since = clock.GetUtcNow() - ResubmitWindow;
        var same = await db.JobApplications.AsNoTracking()
            .Where(a => a.PayloadHash == hash && a.CreatedAtUtc >= since)
            .Select(a => a.Reference)
            .FirstOrDefaultAsync(ct);
        return same is null ? null : Ok(new ApplicationAccepted(same));
    }

    private static bool IsUniqueViolation(DbUpdateException ex, string index) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 } sql && sql.Message.Contains(index, StringComparison.Ordinal);
}
