using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MopBoss.Server.Admin;
using MopBoss.Server.Data;
using MopBoss.Server.Tests.Support;

namespace MopBoss.Server.Tests;

/// <summary>Customer inquiry management through the real API on SQL Server: search, history, concurrency, alerts, permissions.</summary>
[Collection(SqlServerCollection.Name)]
public class AdminRequestsTests(SqlServerFixture sql)
{
    private static async Task<(AdminApiFactory Factory, AdminClient Owner)> SignedInAsync(string? connectionString = null, SqlServerFixture? fixture = null)
    {
        var factory = new AdminApiFactory(connectionString!);
        var device = factory.NewDevice();
        await AdminFlows.ProvisionOwnerAsync(factory, device);
        return (factory, device);
    }

    private static Guid Seed(AdminApiFactory factory, string reference, string name, string? phone, string? email,
        QuoteStatus status = QuoteStatus.New, NotificationStatus alert = NotificationStatus.Sent, int ageDays = 0, string service = "Deep Cleaning")
    {
        var q = Payloads.Quote(reference);
        q.Name = name;
        q.Phone = phone;
        q.Email = email;
        q.Status = status;
        q.Service = service;
        q.CreatedAtUtc = q.UpdatedAtUtc = DateTimeOffset.UtcNow.AddDays(-ageDays);
        factory.Db(db =>
        {
            db.QuoteRequests.Add(q);
            db.NotificationOutbox.Add(new NotificationOutbox
            {
                Id = Guid.NewGuid(),
                QuoteRequestId = q.Id,
                Status = alert,
                Attempts = alert == NotificationStatus.Failed ? 8 : 1,
                LastError = alert == NotificationStatus.Failed ? "Authentication" : null,
                NextAttemptAtUtc = q.CreatedAtUtc,
                CreatedAtUtc = q.CreatedAtUtc,
                UpdatedAtUtc = q.CreatedAtUtc,
                SentAtUtc = alert == NotificationStatus.Sent ? q.CreatedAtUtc : null,
            });
            return db.SaveChanges();
        });
        return q.Id;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage res) => await res.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Search_finds_by_name_email_reference_and_phone_digits_with_status_counts_and_paging()
    {
        var (factory, owner) = await SignedInAsync(await sql.NewMigratedDatabaseAsync());
        await using var _ = factory;
        Seed(factory, "MB-AAAA01", "Dana Whitfield", "(513) 555-0142", "dana.w@example.com");
        Seed(factory, "MB-BBBB02", "Marcus Bell", "513.555.0118", null, QuoteStatus.Contacted, ageDays: 3);
        Seed(factory, "MB-CCCC03", "Priya 50% Nair", null, "priya@example.com", QuoteStatus.Quoted, ageDays: 40, service: "Move-In / Move-Out");
        for (var i = 0; i < 25; i++) Seed(factory, $"MB-P{i:D5}", $"Person {i}", null, $"p{i}@example.com", ageDays: 5);

        async Task<JsonElement> List(string query) => await Json(await owner.GetAsync("/api/admin/requests" + query));
        Assert.Equal("MB-AAAA01", (await List("?q=whitfield")).GetProperty("items")[0].GetProperty("reference").GetString());
        Assert.Equal("MB-AAAA01", (await List("?q=5135550142")).GetProperty("items")[0].GetProperty("reference").GetString());
        Assert.Equal("MB-BBBB02", (await List("?q=555-0118")).GetProperty("items")[0].GetProperty("reference").GetString());
        Assert.Equal("MB-CCCC03", (await List("?q=priya%40example")).GetProperty("items")[0].GetProperty("reference").GetString());
        Assert.Equal("MB-BBBB02", (await List("?q=mb-bbbb")).GetProperty("items")[0].GetProperty("reference").GetString());
        Assert.Equal(1, (await List("?q=50%25")).GetProperty("total").GetInt32()); // % is literal, not a wildcard

        var all = await List("");
        Assert.Equal(28, all.GetProperty("total").GetInt32());
        Assert.Equal(20, all.GetProperty("items").GetArrayLength());
        Assert.Equal(8, (await List("?page=2")).GetProperty("items").GetArrayLength());
        Assert.Equal(1, all.GetProperty("statusCounts").GetProperty("Quoted").GetInt32());
        Assert.Equal(1, (await List("?status=Contacted")).GetProperty("total").GetInt32());
        Assert.Equal(27, (await List("?days=30")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await List("?service=Move-In%20%2F%20Move-Out")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Status_changes_are_recorded_with_who_and_a_stale_copy_cannot_overwrite_a_newer_change()
    {
        var (factory, phone) = await SignedInAsync(await sql.NewMigratedDatabaseAsync());
        await using var _ = factory;
        Seed(factory, "MB-DDDD04", "Owen Park", "(513) 555-0105", "owen@example.com");
        var owner = factory.Db(db => db.Users.Single());
        using var laptop = factory.NewDevice();
        await AdminFlows.SignInAsync(laptop, new Owner(owner.Id, owner.Email!, AdminFlows.Password,
            factory.Db(db => db.UserTokens.Single(t => t.Name == "AuthenticatorKey").Value!), []));

        var seenByPhone = await Json(await phone.GetAsync("/api/admin/requests/MB-DDDD04"));
        var seenByLaptop = await Json(await laptop.GetAsync("/api/admin/requests/MB-DDDD04"));
        Assert.Equal("Inquiry received from the website", seenByPhone.GetProperty("activity")[seenByPhone.GetProperty("activity").GetArrayLength() - 1].GetProperty("what").GetString());

        var quoted = await phone.PostAsync("/api/admin/requests/MB-DDDD04/status",
            new { status = "Quoted", version = seenByPhone.GetProperty("version").GetString(), price = 240m });
        Assert.Equal(HttpStatusCode.OK, quoted.StatusCode);
        var after = await Json(quoted);
        Assert.Equal("Quoted", after.GetProperty("status").GetString());
        Assert.Equal(240m, after.GetProperty("quotedPrice").GetDecimal());
        var top = after.GetProperty("activity")[0];
        Assert.Equal("Moved from New inquiry to Quote provided · Quoted $240.00", top.GetProperty("what").GetString());
        Assert.Equal("Linda Tucker", top.GetProperty("who").GetString());

        // The laptop still shows the old copy: its change is refused, not applied over the phone's.
        var stale = await laptop.PostAsync("/api/admin/requests/MB-DDDD04/status",
            new { status = "Cancelled", version = seenByLaptop.GetProperty("version").GetString(), cancelReason = "Changed their mind" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("Quoted", factory.Db(db => db.QuoteRequests.Single().Status.ToString()));
        Assert.Equal(1, factory.Db(db => db.QuoteActivity.Count()));

        var noReason = await phone.PostAsync("/api/admin/requests/MB-DDDD04/status",
            new { status = "Cancelled", version = after.GetProperty("version").GetString() });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
    }

    [Fact]
    public async Task Notes_are_private_append_only_and_follow_ups_feed_the_dashboard()
    {
        var (factory, owner) = await SignedInAsync(await sql.NewMigratedDatabaseAsync());
        await using var _ = factory;
        Seed(factory, "MB-EEEE05", "Theo Alvarez", "(513) 555-0177", null);
        var detail = await Json(await owner.GetAsync("/api/admin/requests/MB-EEEE05"));

        var note = await owner.PostAsync("/api/admin/requests/MB-EEEE05/notes", new { text = "<b>Gate code</b> 4321" });
        Assert.Equal("<b>Gate code</b> 4321", (await Json(note)).GetProperty("activity")[0].GetProperty("text").GetString()); // stored as plain text
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsync("/api/admin/requests/MB-EEEE05/notes", new { text = "   " })).StatusCode);

        var tomorrow = DateTimeOffset.UtcNow.AddDays(1);
        var follow = await owner.PostAsync("/api/admin/requests/MB-EEEE05/follow-ups", new
        {
            method = "Called",
            outcome = "Left a voicemail",
            nextFollowUp = tomorrow,
            version = detail.GetProperty("version").GetString(),
        });
        Assert.Equal(HttpStatusCode.OK, follow.StatusCode);
        var followed = await Json(follow);
        Assert.Equal("Contacted", followed.GetProperty("status").GetString()); // first contact moves a new inquiry on
        Assert.StartsWith("Contact: Called · Left a voicemail · Follow up", followed.GetProperty("activity")[0].GetProperty("what").GetString());

        var notYet = await Json(await owner.GetAsync($"/api/admin/dashboard?dueBefore={Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O"))}"));
        Assert.Equal(0, notYet.GetProperty("followUpsDue").GetArrayLength());
        var due = await Json(await owner.GetAsync($"/api/admin/dashboard?dueBefore={Uri.EscapeDataString(tomorrow.AddHours(1).ToString("O"))}"));
        Assert.Equal("MB-EEEE05", due.GetProperty("followUpsDue")[0].GetProperty("reference").GetString());
        Assert.Equal(1, due.GetProperty("open").GetProperty("Contacted").GetInt32());

        var bad = await owner.PostAsync("/api/admin/requests/MB-EEEE05/follow-ups",
            new { method = "Carrier pigeon", outcome = "No answer", version = followed.GetProperty("version").GetString() });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Walkthroughs_job_details_and_the_quote_are_recorded_after_contact_and_shown_on_the_dashboard()
    {
        var (factory, owner) = await SignedInAsync(await sql.NewMigratedDatabaseAsync());
        await using var _ = factory;
        Seed(factory, "MB-WALK01", "Nora Vance", "(513) 555-0150", null, QuoteStatus.Contacted);
        static string Version(JsonElement d) => d.GetProperty("version").GetString()!;
        static string When(DateTimeOffset at) => at.ToString("ddd, MMM d 'at' h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
        var d = await Json(await owner.GetAsync("/api/admin/requests/MB-WALK01"));
        Assert.Equal("Call", d.GetProperty("preferredContact").GetString());
        Assert.Equal("Cincinnati 45202", d.GetProperty("location").GetString());
        Assert.Equal("Three bedrooms and two cats.", d.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, d.GetProperty("earlierForm").ValueKind);
        Assert.Equal(JsonValueKind.Null, d.GetProperty("frequency").ValueKind);

        // Linda arranges the walkthrough on the phone: 10:00 in Cincinnati (UTC-5), three days out.
        var walk = new DateTimeOffset(DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(3).AddHours(10), DateTimeKind.Unspecified), TimeSpan.FromHours(-5));
        var scheduled = await owner.PostAsync("/api/admin/requests/MB-WALK01/status",
            new { status = "WalkthroughScheduled", version = Version(d), walkthroughAt = walk });
        Assert.Equal(HttpStatusCode.OK, scheduled.StatusCode);
        d = await Json(scheduled);
        Assert.Equal("WalkthroughScheduled", d.GetProperty("status").GetString());
        Assert.Equal(walk, d.GetProperty("walkthroughAt").GetDateTimeOffset());
        Assert.Equal($"Moved from Contacted to Walkthrough scheduled · Walkthrough {When(walk)}",
            d.GetProperty("activity")[0].GetProperty("what").GetString());

        // The address only arrives once she has spoken with them.
        var details = await owner.PostAsync("/api/admin/requests/MB-WALK01/details", new
        {
            version = Version(d),
            propertyAddress = "  12 Example Lane, Mason, OH 45040 ",
            walkthroughAt = walk,
            inspectionNotes = "Three bedrooms.\nHeavy pet hair in the den.",
            scheduledFor = (DateTimeOffset?)null,
            appointmentDetails = "",
        });
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        d = await Json(details);
        Assert.Equal("12 Example Lane, Mason, OH 45040", d.GetProperty("propertyAddress").GetString());
        Assert.Equal("Three bedrooms.\nHeavy pet hair in the den.", d.GetProperty("inspectionNotes").GetString());
        Assert.Equal("Property address recorded · Inspection notes updated", d.GetProperty("activity")[0].GetProperty("what").GetString());

        // Saving the same details again records nothing new.
        var same = await Json(await owner.PostAsync("/api/admin/requests/MB-WALK01/details", new
        {
            version = Version(d),
            propertyAddress = "12 Example Lane, Mason, OH 45040",
            walkthroughAt = walk,
            inspectionNotes = "Three bedrooms.\nHeavy pet hair in the den.",
        }));
        Assert.Equal(d.GetProperty("activity").GetArrayLength(), same.GetProperty("activity").GetArrayLength());

        var dash = await Json(await owner.GetAsync("/api/admin/dashboard"));
        var visit = Assert.Single(dash.GetProperty("upcoming").EnumerateArray());
        Assert.Equal(("MB-WALK01", "walkthrough", "12 Example Lane, Mason, OH 45040"),
            (visit.GetProperty("reference").GetString(), visit.GetProperty("kind").GetString(), visit.GetProperty("address").GetString()));
        Assert.Equal(1, dash.GetProperty("open").GetProperty("WalkthroughScheduled").GetInt32());

        // After the walkthrough, the quote is recorded by hand, then the cleaning is booked.
        d = await Json(await owner.PostAsync("/api/admin/requests/MB-WALK01/status", new { status = "WalkthroughCompleted", version = Version(d) }));
        Assert.Equal("WalkthroughCompleted", d.GetProperty("status").GetString());
        d = await Json(await owner.PostAsync("/api/admin/requests/MB-WALK01/status", new { status = "Quoted", version = Version(d), price = 185.5m }));
        Assert.Equal(185.5m, d.GetProperty("quotedPrice").GetDecimal());
        var cleaning = walk.AddDays(4);
        d = await Json(await owner.PostAsync("/api/admin/requests/MB-WALK01/status", new { status = "Scheduled", version = Version(d), scheduledFor = cleaning }));
        Assert.Equal($"Moved from Quote provided to Cleaning scheduled · Cleaning {When(cleaning)}",
            d.GetProperty("activity")[0].GetProperty("what").GetString());
        var upcoming = (await Json(await owner.GetAsync("/api/admin/dashboard"))).GetProperty("upcoming");
        Assert.Equal("cleaning", Assert.Single(upcoming.EnumerateArray()).GetProperty("kind").GetString());

        // Every step is in the history and the customer's own message is untouched.
        Assert.Equal("Three bedrooms and two cats.", d.GetProperty("message").GetString());
        Assert.Equal(5, factory.Db(db => db.QuoteActivity.Count()));
    }

    [Theory]
    [InlineData("Bogus")]
    [InlineData("2")]
    [InlineData("")]
    public async Task Unknown_statuses_are_refused(string status)
    {
        var (factory, owner) = await SignedInAsync(await sql.NewMigratedDatabaseAsync());
        await using var _ = factory;
        Seed(factory, "MB-STAT01", "Iris Hale", "(513) 555-0160", null);
        var d = await Json(await owner.GetAsync("/api/admin/requests/MB-STAT01"));
        var res = await owner.PostAsync("/api/admin/requests/MB-STAT01/status", new { status, version = d.GetProperty("version").GetString() });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(QuoteStatus.New, factory.Db(db => db.QuoteRequests.Single().Status));
    }

    [Fact]
    public async Task Inquiries_from_the_earlier_quote_form_keep_their_original_details()
    {
        var (factory, owner) = await SignedInAsync(await sql.NewMigratedDatabaseAsync());
        await using var _ = factory;
        factory.Db(db => { db.QuoteRequests.Add(Payloads.LegacyQuote("MB-OLD001")); return db.SaveChanges(); });

        var d = await Json(await owner.GetAsync("/api/admin/requests/MB-OLD001"));
        var form = d.GetProperty("earlierForm");
        Assert.Equal("House", form.GetProperty("property").GetString());
        Assert.Equal(2, form.GetProperty("bedrooms").GetInt32());
        Assert.Equal("Weekly", form.GetProperty("frequency").GetString());
        Assert.Equal("45202", form.GetProperty("zip").GetString());
        Assert.Equal(JsonValueKind.Null, d.GetProperty("preferredContact").ValueKind);
        Assert.Equal("Quote request received through the earlier website form",
            d.GetProperty("activity")[d.GetProperty("activity").GetArrayLength() - 1].GetProperty("what").GetString());
        var listed = (await Json(await owner.GetAsync("/api/admin/requests?q=MB-OLD001"))).GetProperty("items")[0];
        Assert.Equal("Lee Legacy", listed.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Completed_counts_only_real_completions_and_the_dashboard_lists_recent_activity()
    {
        var (factory, owner) = await SignedInAsync(await sql.NewMigratedDatabaseAsync());
        await using var _ = factory;
        Seed(factory, "MB-FFFF06", "Helen Brooks", null, "helen@example.com", QuoteStatus.Scheduled);
        Seed(factory, "MB-GGGG07", "Legacy Done", null, "legacy@example.com", QuoteStatus.Completed, ageDays: 90);
        var d = await Json(await owner.GetAsync("/api/admin/requests/MB-FFFF06"));
        await owner.PostAsync("/api/admin/requests/MB-FFFF06/status", new { status = "Completed", version = d.GetProperty("version").GetString() });

        var dash = await Json(await owner.GetAsync("/api/admin/dashboard"));
        Assert.Equal(1, dash.GetProperty("completedLast30Days").GetInt32());
        Assert.Equal(2, dash.GetProperty("completedTotal").GetInt32());
        Assert.Contains(dash.GetProperty("recent").EnumerateArray(), e => e.GetProperty("what").GetString() == "Helen Brooks moved to completed");
    }

    [Fact]
    public async Task Alerts_can_be_retried_or_marked_handled_only_while_failed_and_explain_why_in_plain_words()
    {
        var (factory, owner) = await SignedInAsync(await sql.NewMigratedDatabaseAsync());
        await using var _ = factory;
        Seed(factory, "MB-HHHH08", "Marcus Bell", "(513) 555-0118", null, alert: NotificationStatus.Failed);
        Seed(factory, "MB-JJJJ09", "Grace Okafor", null, "grace@example.com", alert: NotificationStatus.Failed);
        Seed(factory, "MB-KKKK10", "Ruth L", null, "ruth@example.com", alert: NotificationStatus.Sent);

        var failed = await owner.Http.GetFromJsonAsync<JsonElement>("/api/admin/alerts?state=failed");
        Assert.Equal(2, failed.GetArrayLength());
        Assert.Contains("sign-in details", failed[0].GetProperty("reason").GetString());
        Assert.DoesNotContain("Authentication", failed[0].GetProperty("reason").GetString()); // never the raw code

        var retried = await Json(await owner.PostAsync("/api/admin/requests/MB-HHHH08/alert/retry"));
        Assert.Equal("pending", retried.GetProperty("alert").GetProperty("state").GetString());
        var row = factory.Db(db => db.NotificationOutbox.Single(n => n.QuoteRequest!.Reference == "MB-HHHH08"));
        Assert.Equal((NotificationStatus.Pending, 0, (string?)null), (row.Status, row.Attempts, row.LastError));
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync("/api/admin/requests/MB-HHHH08/alert/retry")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync("/api/admin/requests/MB-KKKK10/alert/retry")).StatusCode);

        var handled = await Json(await owner.PostAsync("/api/admin/requests/MB-JJJJ09/alert/handled", new { how = "Phoned the customer myself" }));
        Assert.Equal("handled", handled.GetProperty("alert").GetProperty("state").GetString());
        Assert.Equal("Handled another way: Phoned the customer myself", handled.GetProperty("activity")[0].GetProperty("what").GetString());
        Assert.Equal(0, (await owner.Http.GetFromJsonAsync<JsonElement>("/api/admin/alerts?state=failed")).GetArrayLength());
        Assert.Equal(2, factory.Db(db => db.AdminAuditEvents.Count(e => e.Action.StartsWith("alert."))));
    }

    [Fact]
    public async Task Staff_can_work_requests_but_cannot_resolve_alerts_and_nobody_signed_out_can_read_customers()
    {
        var (factory, owner) = await SignedInAsync(await sql.NewMigratedDatabaseAsync());
        await using var _ = factory;
        Seed(factory, "MB-LLLL11", "Ben Foster", "(513) 555-0109", null, alert: NotificationStatus.Failed);

        // A Staff account (defined for later; none exist at launch) made directly, then signed in properly.
        string key;
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
            var staff = new AdminUser { Id = Guid.NewGuid(), UserName = "staff@example.test", Email = "staff@example.test", EmailConfirmed = true, DisplayName = "Staff" };
            Assert.True((await users.CreateAsync(staff, AdminFlows.Password)).Succeeded);
            await users.AddToRoleAsync(staff, AdminRoles.Staff);
            await users.ResetAuthenticatorKeyAsync(staff);
            await users.SetTwoFactorEnabledAsync(staff, true);
            key = (await users.GetAuthenticatorKeyAsync(staff))!;
        }
        using var staffDevice = factory.NewDevice();
        await AdminFlows.SignInAsync(staffDevice, new Owner(Guid.Empty, "staff@example.test", AdminFlows.Password, key, []));

        Assert.Equal(HttpStatusCode.OK, (await staffDevice.GetAsync("/api/admin/requests/MB-LLLL11")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staffDevice.PostAsync("/api/admin/requests/MB-LLLL11/notes", new { text = "Called back" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staffDevice.PostAsync("/api/admin/requests/MB-LLLL11/alert/retry")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staffDevice.PostAsync("/api/admin/requests/MB-LLLL11/alert/handled", new { how = "x" })).StatusCode);

        using var stranger = factory.NewDevice();
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/admin/requests?q=ben")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/admin/requests/MB-LLLL11")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/admin/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/admin/requests/MB-NOPE00")).StatusCode);
    }

    [Fact]
    public async Task Request_management_works_with_only_the_least_privilege_grants()
    {
        var cs = await sql.NewMigratedDatabaseAsync();
        var (factory, owner) = await SignedInAsync(await sql.RuntimeLoginAsync(cs, expectedGrants: 17));
        await using var _ = factory;
        await using (var admin = SqlServerFixture.Context(cs))
        {
            var q = Payloads.Quote("MB-MMMM12");
            admin.QuoteRequests.Add(q);
            admin.NotificationOutbox.Add(new NotificationOutbox
            {
                Id = Guid.NewGuid(),
                QuoteRequestId = q.Id,
                Status = NotificationStatus.Failed,
                Attempts = 8,
                NextAttemptAtUtc = q.CreatedAtUtc,
                CreatedAtUtc = q.CreatedAtUtc,
                UpdatedAtUtc = q.CreatedAtUtc,
            });
            await admin.SaveChangesAsync();
        }
        var d = await Json(await owner.GetAsync("/api/admin/requests/MB-MMMM12"));
        var s = await owner.PostAsync("/api/admin/requests/MB-MMMM12/status", new { status = "Contacted", version = d.GetProperty("version").GetString() });
        Assert.Equal(HttpStatusCode.OK, s.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync("/api/admin/requests/MB-MMMM12/notes", new { text = "ok" })).StatusCode);
        var withNote = await Json(await owner.GetAsync("/api/admin/requests/MB-MMMM12"));
        var details = await owner.PostAsync("/api/admin/requests/MB-MMMM12/details", new
        {
            version = withNote.GetProperty("version").GetString(),
            propertyAddress = "1 Example Way",
            walkthroughAt = DateTimeOffset.UtcNow.AddDays(2),
            inspectionNotes = "Two floors",
        });
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        var walked = await owner.PostAsync("/api/admin/requests/MB-MMMM12/status",
            new { status = "WalkthroughCompleted", version = (await Json(details)).GetProperty("version").GetString() });
        Assert.Equal(HttpStatusCode.OK, walked.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync("/api/admin/requests/MB-MMMM12/alert/retry")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/admin/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/admin/requests?q=555")).StatusCode);
    }
}
