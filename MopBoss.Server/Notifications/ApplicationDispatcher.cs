using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MopBoss.Server.Configuration;
using MopBoss.Server.Data;

namespace MopBoss.Server.Notifications;

/// <summary>
/// Emails Linda about new job applications and deletes applications past their retention
/// period. Runs inside <see cref="NotificationWorker"/> after customer inquiries, with the same
/// lease, deadline and retry rules as <see cref="NotificationDispatcher"/> (claims are guarded by
/// the row version, so several workers cannot send the same application at once).
/// </summary>
public class ApplicationDispatcher(
    MopBossDbContext db,
    IApplicationNotifier notifier,
    IOptions<NotificationOptions> options,
    TimeProvider clock,
    ILogger<ApplicationDispatcher> logger)
{
    /// <summary>Emails up to one batch of due applications. Returns how many were attempted.</summary>
    public async Task<int> DispatchDueAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var attempted = 0;
        while (attempted < settings.BatchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = await ClaimNextAsync(settings, cancellationToken);
            if (row is null) break;
            attempted++;
            await DeliverAsync(row, settings, cancellationToken);
            db.ChangeTracker.Clear();
        }
        return attempted;
    }

    /// <summary>Deletes applications older than <see cref="JobApplication.RetentionDays"/>. Returns how many.</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken)
    {
        var cutoff = clock.GetUtcNow().AddDays(-JobApplication.RetentionDays);
        var deleted = await db.JobApplications.Where(a => a.CreatedAtUtc < cutoff).ExecuteDeleteAsync(cancellationToken);
        if (deleted > 0)
            logger.LogInformation("Deleted {Count} job application(s) older than {Days} days.", deleted, JobApplication.RetentionDays);
        return deleted;
    }

    private async Task<JobApplication?> ClaimNextAsync(NotificationOptions settings, CancellationToken ct)
    {
        for (var contention = 0; contention < 5; contention++)
        {
            var now = clock.GetUtcNow();
            var row = await db.JobApplications
                .Where(a => a.EmailStatus == NotificationStatus.Pending
                    && a.NextEmailAtUtc <= now
                    && (a.EmailLockedUntilUtc == null || a.EmailLockedUntilUtc < now))
                .OrderBy(a => a.NextEmailAtUtc)
                .FirstOrDefaultAsync(ct);
            if (row is null) return null;
            row.EmailLockedUntilUtc = now.AddSeconds(settings.LeaseSeconds);
            try
            {
                await db.SaveChangesAsync(ct);
                return row;
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear(); // another worker claimed it (or changed it): look again
            }
        }
        return null;
    }

    private async Task DeliverAsync(JobApplication row, NotificationOptions settings, CancellationToken stopping)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        deadline.CancelAfter(NotificationDispatcher.DeliveryBudget(settings));
        var now = clock.GetUtcNow();
        try
        {
            var result = await notifier.NotifyAsync(row, deadline.Token);
            row.EmailStatus = result == DeliveryResult.Delivered ? NotificationStatus.Sent : NotificationStatus.Suppressed;
            row.EmailSentAtUtc = result == DeliveryResult.Delivered ? clock.GetUtcNow() : null;
            row.EmailError = null;
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // Shutting down: release the lease so the next start retries; the attempt is not counted.
            row.EmailLockedUntilUtc = null;
            await SaveQuietlyAsync(row);
            throw;
        }
        catch (Exception ex)
        {
            row.EmailAttempts++;
            row.EmailError = RetryPolicy.SafeSummary(ex);
            if (RetryPolicy.IsPermanent(ex) || row.EmailAttempts >= settings.MaxAttempts)
            {
                row.EmailStatus = NotificationStatus.Failed;
                logger.LogError("Job application {Reference} could not be emailed to Linda ({Error}); it is still in the Command Center.",
                    row.Reference, row.EmailError);
            }
            else
            {
                row.NextEmailAtUtc = now + RetryPolicy.NextDelay(row.EmailAttempts, settings, Random.Shared.NextDouble());
                logger.LogWarning("Emailing job application {Reference} failed ({Error}); retry {Attempt} at {Next}.",
                    row.Reference, row.EmailError, row.EmailAttempts, row.NextEmailAtUtc);
            }
        }
        row.EmailLockedUntilUtc = null;
        await SaveQuietlyAsync(row);
    }

    /// <summary>
    /// Saves the delivery fields. If Linda changed the application meanwhile (status), only the
    /// delivery fields are written over her change; if she deleted it, there is nothing to save.
    /// </summary>
    private async Task SaveQuietlyAsync(JobApplication row)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
                return;
            }
            catch (DbUpdateConcurrencyException ex)
            {
                var entry = ex.Entries.Single();
                var current = await entry.GetDatabaseValuesAsync(CancellationToken.None);
                if (current is null) return; // deleted meanwhile
                entry.OriginalValues.SetValues(current); // only the delivery fields are marked modified
            }
        }
        logger.LogWarning("Could not record the email state of job application {Reference}.", row.Reference);
    }
}
