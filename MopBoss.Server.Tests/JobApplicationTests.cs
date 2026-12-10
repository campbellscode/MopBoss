using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MopBoss.Server.Applications;
using MopBoss.Server.Configuration;
using MopBoss.Server.Data;
using MopBoss.Server.Notifications;
using MopBoss.Server.Quotes;
using MopBoss.Server.Tests.Support;

namespace MopBoss.Server.Tests;

internal static class Applicants
{
    public static object Valid(
        string name = "Jordan Lee", string phone = "(513) 555-0142", string? email = "jordan@example.com",
        string preferredContact = "Text", string availability = "Part-time", string experience = "1 to 3 years",
        bool? hasTransportation = true, string about = "Two years cleaning homes. Detail-minded.", string website = "") => new
        {
            name,
            phone,
            email,
            preferredContact,
            location = "Mason",
            availability,
            experience,
            hasTransportation,
            about,
            website,
            submittedAt = "2026-12-10T12:00:00.000Z",
        };

    public static JobApplication Entity(string reference = "AP-TEST01", int ageDays = 0)
    {
        var at = DateTimeOffset.UtcNow.AddDays(-ageDays);
        return new JobApplication
        {
            Id = Guid.NewGuid(),
            Reference = reference,
            IdempotencyKey = Guid.NewGuid(),
            PayloadHash = new string('A', 64),
            CreatedAtUtc = at,
            UpdatedAtUtc = at,
            NextEmailAtUtc = at,
            Name = "Jordan Lee",
            Phone = "(513) 555-0142",
            Email = "jordan@example.com",
            PreferredContact = "Text",
            Location = "Mason",
            Availability = "Part-time",
            Experience = "1 to 3 years",
            HasTransportation = true,
            About = "Two years cleaning homes.",
        };
    }
}

/// <summary>The public application endpoint (EF Core in-memory, worker off).</summary>
public class JobApplicationApiTests : IDisposable
{
    private readonly QuoteApiFactory _factory = new();
    private readonly HttpClient _client;

    public JobApplicationApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private Task<HttpResponseMessage> Post(object payload, Guid? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/applications") { Content = JsonContent.Create(payload) };
        request.Headers.Add(InquiriesController.IdempotencyHeader, (key ?? Guid.NewGuid()).ToString());
        return _client.SendAsync(request);
    }

    private static async Task<string> ReferenceOf(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<ApplicationsController.ApplicationAccepted>())!.Reference;

    [Fact]
    public async Task Stores_the_application_and_leaves_the_email_to_the_worker()
    {
        var response = await Post(Applicants.Valid());

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var reference = await ReferenceOf(response);
        Assert.Matches(@"^AP-[23456789ABCDEFGHJKMNPQRSTUVWXYZ]{6}$", reference);
        var stored = _factory.Query(db => db.JobApplications.Single());
        Assert.Equal(reference, stored.Reference);
        Assert.Equal(ApplicationStatus.New, stored.Status);
        Assert.Equal("Jordan Lee", stored.Name);
        Assert.Equal("Part-time", stored.Availability);
        Assert.True(stored.HasTransportation);
        Assert.Equal(NotificationStatus.Pending, stored.EmailStatus);
        Assert.Equal(0, _factory.Query(db => db.QuoteRequests.Count())); // never a customer inquiry
    }

    [Theory]
    [InlineData("availability")]
    [InlineData("experience")]
    [InlineData("hasTransportation")]
    [InlineData("phone")]
    public async Task Refuses_missing_or_unlisted_answers(string field)
    {
        var payload = field switch
        {
            "availability" => Applicants.Valid(availability: "Weekends only"),
            "experience" => Applicants.Valid(experience: "Lots"),
            "hasTransportation" => Applicants.Valid(hasTransportation: null),
            _ => Applicants.Valid(phone: "555"),
        };
        var response = await Post(payload);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, await response.Content.ReadAsStringAsync());
        Assert.Equal(0, _factory.Query(db => db.JobApplications.Count()));
    }

    [Fact]
    public async Task A_retry_or_a_resend_is_the_same_application_and_a_reused_key_is_refused()
    {
        var key = Guid.NewGuid();
        var first = await ReferenceOf(await Post(Applicants.Valid(), key));
        var retry = await Post(Applicants.Valid(), key);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(first, await ReferenceOf(retry));

        var resend = await Post(Applicants.Valid()); // new key, same details
        Assert.Equal(first, await ReferenceOf(resend));

        var reused = await Post(Applicants.Valid(name: "Somebody Else"), key);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reused.StatusCode);
        Assert.Equal(1, _factory.Query(db => db.JobApplications.Count()));
    }

    [Fact]
    public async Task A_bot_filling_the_honeypot_looks_accepted_but_nothing_is_stored()
    {
        var response = await Post(Applicants.Valid(website: "http://spam.example"));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(0, _factory.Query(db => db.JobApplications.Count()));
    }
}

/// <summary>Emailing Linda about applications (in-memory database, fake notifier).</summary>
public class ApplicationDispatcherTests
{
    private sealed class FakeApplicationNotifier : IApplicationNotifier
    {
        public Queue<Exception> Failures { get; } = new();
        public List<string> Sent { get; } = [];

        public Task<DeliveryResult> NotifyAsync(JobApplication application, CancellationToken cancellationToken)
        {
            if (Failures.TryDequeue(out var ex)) throw ex;
            Sent.Add(application.Reference);
            return Task.FromResult(DeliveryResult.Delivered);
        }
    }

    private static (MopBossDbContext Db, ApplicationDispatcher Dispatcher, FakeApplicationNotifier Notifier) Create()
    {
        var db = new MopBossDbContext(new DbContextOptionsBuilder<MopBossDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var notifier = new FakeApplicationNotifier();
        var dispatcher = new ApplicationDispatcher(db, notifier, Options.Create(new NotificationOptions()), TimeProvider.System,
            NullLogger<ApplicationDispatcher>.Instance);
        return (db, dispatcher, notifier);
    }

    [Fact]
    public async Task Emails_a_new_application_once()
    {
        var (db, dispatcher, notifier) = Create();
        db.JobApplications.Add(Applicants.Entity());
        await db.SaveChangesAsync();

        Assert.Equal(1, await dispatcher.DispatchDueAsync(CancellationToken.None));
        Assert.Equal(0, await dispatcher.DispatchDueAsync(CancellationToken.None));
        Assert.Equal(["AP-TEST01"], notifier.Sent);
        var row = await db.JobApplications.AsNoTracking().SingleAsync();
        Assert.Equal(NotificationStatus.Sent, row.EmailStatus);
        Assert.NotNull(row.EmailSentAtUtc);
    }

    [Fact]
    public async Task A_temporary_failure_is_retried_later_with_a_safe_error()
    {
        var (db, dispatcher, notifier) = Create();
        db.JobApplications.Add(Applicants.Entity());
        await db.SaveChangesAsync();
        notifier.Failures.Enqueue(new TimeoutException("smtp.example.test did not answer for jordan@example.com"));

        await dispatcher.DispatchDueAsync(CancellationToken.None);

        var row = await db.JobApplications.AsNoTracking().SingleAsync();
        Assert.Equal(NotificationStatus.Pending, row.EmailStatus);
        Assert.Equal(1, row.EmailAttempts);
        Assert.Equal("Timeout", row.EmailError); // never the message text
        Assert.True(row.NextEmailAtUtc > DateTimeOffset.UtcNow);
        Assert.Empty(notifier.Sent);
    }

    [Fact]
    public void The_email_carries_every_answer_and_is_marked_outside_production()
    {
        var smtp = new SmtpOptions { Host = "smtp.example.test", From = "Mop Boss <quotes@example.test>", To = "linda@example.test", DevelopmentRecipientOverride = "test-inbox@example.test" };
        var test = SmtpQuoteNotifier.BuildApplicationMessage(Applicants.Entity(), smtp, isProduction: false, "<a@x>");
        Assert.Equal("test-inbox@example.test", test.To.Mailboxes.Single().Address);
        Assert.StartsWith("[TEST] New Job Application AP-TEST01 from Jordan Lee", test.Subject);
        Assert.Empty(test.ReplyTo);

        var live = SmtpQuoteNotifier.BuildApplicationMessage(Applicants.Entity(), smtp, isProduction: true, "<a@x>");
        Assert.Equal("linda@example.test", live.To.Mailboxes.Single().Address);
        Assert.Equal("jordan@example.com", live.ReplyTo.Mailboxes.Single().Address);
        foreach (var line in new[] { "Availability:      Part-time", "Experience:        1 to 3 years", "Transportation:    Yes", "Two years cleaning homes." })
            Assert.Contains(line, live.TextBody);
        Assert.Null(live.HtmlBody);
    }
}

/// <summary>Job applications in the Command Center, on SQL Server with the runtime permissions.</summary>
[Collection(SqlServerCollection.Name)]
public class AdminApplicationsTests(SqlServerFixture sql)
{
    [Fact]
    public async Task The_owner_lists_reads_updates_and_deletes_applications_and_old_ones_are_deleted_automatically()
    {
        // Runs as the runtime login with only the least-privilege grants (DELETE on JobApplications included).
        var factory = new AdminApiFactory(await sql.RuntimeLoginAsync(await sql.NewMigratedDatabaseAsync(), expectedGrants: 18));
        await using var _ = factory;
        var owner = factory.NewDevice();
        await AdminFlows.ProvisionOwnerAsync(factory, owner);
        factory.Db(db =>
        {
            db.JobApplications.Add(Applicants.Entity("AP-NEW001"));
            db.JobApplications.Add(Applicants.Entity("AP-OLD001", ageDays: JobApplication.RetentionDays + 1));
            return db.SaveChanges();
        });

        var list = await owner.JsonAsync(await owner.GetAsync("/api/admin/applications"));
        Assert.Equal(["AP-NEW001", "AP-OLD001"], list.EnumerateArray().Select(a => a.GetProperty("reference").GetString()));

        var detail = await owner.JsonAsync(await owner.GetAsync("/api/admin/applications/AP-NEW001"));
        Assert.Equal("(513) 555-0142", detail.GetProperty("phone").GetString());
        Assert.True(detail.GetProperty("hasTransportation").GetBoolean());

        var changed = await owner.PostAsync("/api/admin/applications/AP-NEW001/status", new { status = "Contacted" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("Contacted", (await owner.JsonAsync(changed)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await owner.PostAsync("/api/admin/applications/AP-NEW001/status", new { status = "Promoted" })).StatusCode);

        // Automatic deletion after the retention period, with the runtime login's permissions.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var deleted = await scope.ServiceProvider.GetRequiredService<ApplicationDispatcher>().PurgeExpiredAsync(CancellationToken.None);
            Assert.Equal(1, deleted);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await owner.SendAsync(HttpMethod.Delete, "/api/admin/applications/AP-NEW001")).StatusCode);
        Assert.Equal(0, factory.Db(db => db.JobApplications.Count()));
        Assert.Equal(2, factory.Db(db => db.AdminAuditEvents.Count(e => e.Action.StartsWith("application."))));
    }
}
