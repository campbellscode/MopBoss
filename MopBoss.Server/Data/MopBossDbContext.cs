using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MopBoss.Server.Admin;
using MopBoss.Server.Content;

namespace MopBoss.Server.Data;

public class MopBossDbContext(DbContextOptions<MopBossDbContext> options)
    : IdentityDbContext<AdminUser, AdminRole, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<QuoteRequest> QuoteRequests => Set<QuoteRequest>();
    public DbSet<NotificationOutbox> NotificationOutbox => Set<NotificationOutbox>();
    public DbSet<IdempotencyKey> IdempotencyKeys => Set<IdempotencyKey>();
    public DbSet<QuoteActivity> QuoteActivity => Set<QuoteActivity>();
    public DbSet<ContentRevision> ContentRevisions => Set<ContentRevision>();
    public DbSet<Media.MediaAsset> MediaAssets => Set<Media.MediaAsset>();
    public DbSet<AdminSession> AdminSessions => Set<AdminSession>();
    public DbSet<AdminAuditEvent> AdminAuditEvents => Set<AdminAuditEvent>();
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;
    public DbSet<JobApplication> JobApplications => Set<JobApplication>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder); // Identity tables
        ConfigureAdmin(modelBuilder);

        modelBuilder.Entity<JobApplication>(e =>
        {
            e.ToTable("JobApplications", t =>
            {
                t.HasCheckConstraint("CK_JobApplications_Status", "[Status] IN ('New','Contacted','Hired','NotAFit')");
                t.HasCheckConstraint("CK_JobApplications_PreferredContact", "[PreferredContact] IN ('Call','Text','Email')");
            });
            e.HasKey(a => a.Id);
            e.Property(a => a.Reference).HasMaxLength(QuoteLimits.Reference).IsUnicode(false);
            e.HasIndex(a => a.Reference).IsUnique();
            e.HasIndex(a => a.IdempotencyKey).IsUnique();
            e.Property(a => a.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
            e.HasIndex(a => new { a.PayloadHash, a.CreatedAtUtc });
            e.Property(a => a.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
            e.Property(a => a.Name).HasMaxLength(QuoteLimits.Name);
            e.Property(a => a.Phone).HasMaxLength(QuoteLimits.Phone);
            e.Property(a => a.Email).HasMaxLength(QuoteLimits.Email);
            e.Property(a => a.PreferredContact).HasMaxLength(QuoteLimits.ContactMethod).IsUnicode(false);
            e.Property(a => a.Location).HasMaxLength(QuoteLimits.Location);
            e.Property(a => a.Availability).HasMaxLength(QuoteLimits.Choice);
            e.Property(a => a.Experience).HasMaxLength(QuoteLimits.Choice);
            e.Property(a => a.About).HasMaxLength(Applications.ApplicationLimits.About);
            e.Property(a => a.EmailStatus).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
            e.Property(a => a.EmailError).HasMaxLength(200).IsUnicode(false);
            e.HasIndex(a => new { a.EmailStatus, a.NextEmailAtUtc });
            e.HasIndex(a => a.CreatedAtUtc);
            e.Property(a => a.RowVersion).IsRowVersion();
        });

        modelBuilder.Entity<Media.MediaAsset>(e =>
        {
            e.ToTable("MediaAssets");
            e.HasKey(a => a.Id);
            e.Property(a => a.PublicId).HasMaxLength(Media.MediaLimits.PublicId).IsUnicode(false);
            e.HasIndex(a => a.PublicId).IsUnique();
            e.Property(a => a.FileName).HasMaxLength(Media.MediaLimits.FileName);
            e.Property(a => a.AltText).HasMaxLength(Media.MediaLimits.AltText);
            e.Property(a => a.Variants).HasMaxLength(Media.MediaLimits.Variants).IsUnicode(false);
            e.Property(a => a.RowVersion).IsRowVersion();
            e.Ignore(a => a.VariantWidths);
            e.HasIndex(a => a.CreatedAtUtc);
        });

        modelBuilder.Entity<ContentRevision>(e =>
        {
            e.ToTable("ContentRevisions");
            e.HasKey(r => r.Id);
            e.Property(r => r.DocumentKey).HasMaxLength(ContentLimits.Key).IsUnicode(false);
            e.Property(r => r.State).HasConversion<string>().HasMaxLength(12).IsUnicode(false);
            e.Property(r => r.RowVersion).IsRowVersion();
            e.HasIndex(r => new { r.DocumentKey, r.Version }).IsUnique();
            // At most one draft and one live version per area of the website.
            e.HasIndex(r => r.DocumentKey).IsUnique().HasFilter("[State] = 'Draft'").HasDatabaseName("UX_ContentRevisions_Draft");
            e.HasIndex(r => r.DocumentKey).IsUnique().HasFilter("[State] = 'Published'").HasDatabaseName("UX_ContentRevisions_Published");
        });

        modelBuilder.Entity<QuoteRequest>(e =>
        {
            e.ToTable("QuoteRequests", t =>
            {
                t.HasCheckConstraint("CK_QuoteRequests_Status",
                    "[Status] IN ('New','Contacted','WalkthroughScheduled','WalkthroughCompleted','Quoted','Scheduled','Completed','Cancelled')");
                t.HasCheckConstraint("CK_QuoteRequests_Bedrooms", "[Bedrooms] BETWEEN 0 AND 9");
                t.HasCheckConstraint("CK_QuoteRequests_Bathrooms", "[Bathrooms] BETWEEN 1 AND 9");
                t.HasCheckConstraint("CK_QuoteRequests_ContactRoute", "[Phone] IS NOT NULL OR [Email] IS NOT NULL");
                t.HasCheckConstraint("CK_QuoteRequests_PreferredContact",
                    "[PreferredContact] IS NULL OR [PreferredContact] IN ('Call','Text','Email')");
            });
            e.HasKey(q => q.Id);
            e.Property(q => q.Reference).HasMaxLength(QuoteLimits.Reference).IsUnicode(false);
            e.HasIndex(q => q.Reference).IsUnique();
            e.Property(q => q.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
            e.Property(q => q.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
            e.HasIndex(q => new { q.PayloadHash, q.CreatedAtUtc });
            e.Property(q => q.Service).HasMaxLength(QuoteLimits.Choice);
            e.Property(q => q.ServiceKey).HasMaxLength(QuoteLimits.ServiceKey).IsUnicode(false);
            e.Property(q => q.Property).HasMaxLength(QuoteLimits.Choice);
            e.Property(q => q.SquareFeet).HasMaxLength(QuoteLimits.Choice);
            e.Property(q => q.Frequency).HasMaxLength(QuoteLimits.Choice);
            e.Property(q => q.Name).HasMaxLength(QuoteLimits.Name);
            e.Property(q => q.Phone).HasMaxLength(QuoteLimits.Phone);
            e.Property(q => q.Email).HasMaxLength(QuoteLimits.Email);
            e.Property(q => q.Zip).HasMaxLength(QuoteLimits.Zip);
            e.Property(q => q.Notes).HasMaxLength(QuoteLimits.Notes);
            e.Property(q => q.PreferredContact).HasMaxLength(QuoteLimits.ContactMethod).IsUnicode(false);
            e.Property(q => q.Location).HasMaxLength(QuoteLimits.Location);
            e.Property(q => q.PropertyAddress).HasMaxLength(QuoteLimits.PropertyAddress);
            e.Property(q => q.InspectionNotes).HasMaxLength(QuoteLimits.InspectionNotes);
            e.Property(q => q.AppointmentDetails).HasMaxLength(QuoteLimits.AppointmentDetails);
            e.HasIndex(q => q.WalkthroughAtUtc).HasFilter("[WalkthroughAtUtc] IS NOT NULL");
            e.HasIndex(q => q.CreatedAtUtc);
            e.HasIndex(q => new { q.Status, q.CreatedAtUtc });
            e.Property(q => q.QuotedPrice).HasPrecision(10, 2);
            e.Property(q => q.CancelReason).HasMaxLength(QuoteLimits.CancelReason);
            e.Property(q => q.RowVersion).IsRowVersion();
            e.HasIndex(q => q.FollowUpDueUtc).HasFilter("[FollowUpDueUtc] IS NOT NULL");
        });

        modelBuilder.Entity<QuoteActivity>(e =>
        {
            e.ToTable("QuoteActivity", t => t.HasCheckConstraint("CK_QuoteActivity_Amount", "[Amount] IS NULL OR [Amount] >= 0"));
            e.HasKey(a => a.Id);
            e.Property(a => a.Kind).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
            e.Property(a => a.FromStatus).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
            e.Property(a => a.ToStatus).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
            e.Property(a => a.Text).HasMaxLength(QuoteLimits.ActivityText);
            e.Property(a => a.Amount).HasPrecision(10, 2);
            e.HasOne(a => a.QuoteRequest).WithMany(q => q.Activity).HasForeignKey(a => a.QuoteRequestId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(a => new { a.QuoteRequestId, a.Id });
            e.HasIndex(a => a.CreatedAtUtc);
        });

        modelBuilder.Entity<IdempotencyKey>(e =>
        {
            e.ToTable("IdempotencyKeys");
            e.HasKey(k => k.Key);
            e.Property(k => k.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
            e.HasOne(k => k.QuoteRequest).WithMany(q => q.IdempotencyKeys)
                .HasForeignKey(k => k.QuoteRequestId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(k => k.QuoteRequestId);
        });

        modelBuilder.Entity<NotificationOutbox>(e =>
        {
            e.ToTable("NotificationOutbox", t =>
            {
                t.HasCheckConstraint("CK_NotificationOutbox_Status",
                    "[Status] IN ('Pending','Sent','Failed','HandledManually','Suppressed')");
                t.HasCheckConstraint("CK_NotificationOutbox_Attempts", "[Attempts] >= 0");
            });
            e.HasKey(n => n.Id);
            e.Property(n => n.Kind).HasMaxLength(40).IsUnicode(false);
            e.Property(n => n.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
            e.Property(n => n.LastError).HasMaxLength(200);
            e.Property(n => n.ConcurrencyStamp).IsConcurrencyToken();
            e.Ignore(n => n.MessageId);
            e.HasOne(n => n.QuoteRequest).WithOne(q => q.Notification)
                .HasForeignKey<NotificationOutbox>(n => n.QuoteRequestId)
                .OnDelete(DeleteBehavior.Restrict);
            // One-to-one: the unique index on QuoteRequestId means a request can never have
            // two queued notifications, which guards against duplicate sends being queued.
            // The worker's query: due Pending rows.
            e.HasIndex(n => new { n.Status, n.NextAttemptAtUtc });
        });
    }
    private static void ConfigureAdmin(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AdminUser>(e =>
        {
            e.Property(u => u.DisplayName).HasMaxLength(AdminLimits.DisplayName);
        });

        // Fixed roles; permissions per role are defined in code (Permissions), not in the database.
        modelBuilder.Entity<AdminRole>().HasData(
            new AdminRole(AdminRoles.Owner) { Id = AdminRoles.OwnerId, NormalizedName = "OWNER", ConcurrencyStamp = "1f6c7a0e-owner" },
            new AdminRole(AdminRoles.Staff) { Id = AdminRoles.StaffId, NormalizedName = "STAFF", ConcurrencyStamp = "1f6c7a0e-staff" },
            new AdminRole(AdminRoles.SuperAdmin) { Id = AdminRoles.SuperAdminId, NormalizedName = "SUPERADMIN", ConcurrencyStamp = "1f6c7a0e-superadmin" });

        modelBuilder.Entity<AdminSession>(e =>
        {
            e.ToTable("AdminSessions");
            e.HasKey(s => s.Id);
            e.Property(s => s.Device).HasMaxLength(AdminLimits.Device);
            e.Property(s => s.Network).HasMaxLength(AdminLimits.Network).IsUnicode(false);
            e.HasOne<AdminUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(s => new { s.UserId, s.RevokedAtUtc });
        });

        modelBuilder.Entity<AdminAuditEvent>(e =>
        {
            e.ToTable("AdminAuditEvents");
            e.HasKey(a => a.Id);
            e.Property(a => a.Action).HasMaxLength(AdminLimits.AuditAction).IsUnicode(false);
            e.Property(a => a.TargetType).HasMaxLength(AdminLimits.AuditTarget).IsUnicode(false);
            e.Property(a => a.TargetId).HasMaxLength(AdminLimits.AuditTarget).IsUnicode(false);
            e.Property(a => a.Summary).HasMaxLength(AdminLimits.AuditSummary);
            e.Property(a => a.Network).HasMaxLength(AdminLimits.Network).IsUnicode(false);
            // No foreign key to users: the trail must outlive any account.
            e.HasIndex(a => a.OccurredAtUtc);
            e.HasIndex(a => new { a.ActorUserId, a.Id });
            e.HasIndex(a => new { a.TargetType, a.TargetId });
        });
    }
}

/// <summary>Column and input length limits, shared by validation and the schema.</summary>
public static class QuoteLimits
{
    public const int Reference = 12;
    public const int Choice = 100;
    public const int ServiceKey = 40;
    public const int Name = 120;
    public const int Phone = 40;
    public const int Email = 254;
    public const int Zip = 10;
    public const int Notes = 2000;
    public const int CancelReason = 200;
    public const int ActivityText = 2000;
    public const int ContactMethod = 10;
    public const int Location = 100;
    public const int PropertyAddress = 300;
    public const int InspectionNotes = 2000;
    public const int AppointmentDetails = 500;
}
