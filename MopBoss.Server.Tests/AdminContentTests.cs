using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MopBoss.Server.Configuration;
using MopBoss.Server.Content;
using MopBoss.Server.Tests.Support;

namespace MopBoss.Server.Tests;

/// <summary>Website content: validation, private drafts, atomic publishing, history, restore, concurrency.</summary>
[Collection(SqlServerCollection.Name)]
public class AdminContentTests(SqlServerFixture sql)
{
    private static object Fields(params (string Path, string Value)[] fields) =>
        new { fields = fields.ToDictionary(f => f.Path, f => f.Value) };

    private static async Task<JsonElement> Json(HttpResponseMessage res) => await res.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<(AdminApiFactory, AdminClient)> SignedInAsync(string? connectionString = null)
    {
        var factory = new AdminApiFactory(connectionString ?? await sql.NewMigratedDatabaseAsync());
        var device = factory.NewDevice();
        await AdminFlows.ProvisionOwnerAsync(factory, device);
        return (factory, device);
    }

    [Theory]
    [InlineData("home.hero.unknown", "x", "isn't one that can be edited")]
    [InlineData("home.hero.intro.desktop", "line one\u0007bell", "characters that can't be used")]
    [InlineData("home.hero.headingLines.0", "two\nlines", "one line")]
    [InlineData("home.hero.headingLines.0", "This headline is far too long to fit", "20 characters")]
    [InlineData("home.value.heading", "Odd *accent", "pair of *")]
    [InlineData("linda.note", "Click [here](javascript:alert(1))", "links can only go")]
    [InlineData("linda.note", "See [this](https://evil.example)", "links can only go")]
    [InlineData("linda.note", "See [this](//evil.example)", "links can only go")]
    public void Content_is_checked_against_the_shared_schema(string path, string value, string expected)
    {
        var key = path.StartsWith("linda") ? "home" : path.Split('.')[0] == "aboutPage" ? "about" : "home";
        var outcome = ContentSchema.Validate(key, JsonSerializer.SerializeToElement(Fields((path, value))));
        Assert.False(outcome.Ok);
        Assert.Contains(expected, outcome.Error);
    }

    [Fact]
    public async Task Restoring_a_version_from_before_contact_first_restores_her_edits_but_never_the_retired_quote_wording()
    {
        var (factory, owner) = await SignedInAsync();
        await using var _ = factory;
        // A version published before the contact-first change: one edit to a field that still
        // exists, and quote wording under paths that were retired.
        factory.Db(db =>
        {
            db.ContentRevisions.Add(new ContentRevision
            {
                DocumentKey = "home",
                Version = 1,
                State = RevisionState.Superseded,
                BodyJson = JsonSerializer.Serialize(Fields(
                    ("home.hero.mess", "clutter"),
                    ("home.hero.lead.mobile", "Get an instant online quote in 60 seconds"),
                    ("home.how.steps.0.title", "Get your quote online"))),
                CreatedAtUtc = DateTimeOffset.UtcNow.AddMonths(-1),
                UpdatedAtUtc = DateTimeOffset.UtcNow.AddMonths(-1),
                PublishedAtUtc = DateTimeOffset.UtcNow.AddMonths(-1),
            });
            return db.SaveChanges();
        });

        var restored = await owner.PostAsync("/api/admin/content/home/history/1/restore", new { token = (string?)null });
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        var fields = (await Json(restored)).GetProperty("draft").GetProperty("body").GetProperty("fields");
        Assert.Equal("clutter", fields.GetProperty("home.hero.mess").GetString());
        Assert.DoesNotContain("quote", fields.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Single(fields.EnumerateObject());

        // The history itself is untouched, and the audit says what was left out.
        Assert.Contains("instant online quote", factory.Db(db => db.ContentRevisions.Single(r => r.DocumentKey == "home" && r.Version == 1).BodyJson));
        Assert.Contains("2 retired field(s) left out", factory.Db(db => db.AdminAuditEvents.Single(e => e.Action == "content.restore").Summary));
    }

    [Fact]
    public void Business_info_fields_validate_emails_phones_https_links_and_choices()
    {
        static string? Check(string path, string value) =>
            ContentSchema.Validate("business", JsonSerializer.SerializeToElement(Fields((path, value)))).Error;
        Assert.Null(Check("business.email", "hello@example.com"));
        Assert.NotNull(Check("business.email", "not an email"));
        Assert.Null(Check("business.email", "")); // empty hides it
        Assert.NotNull(Check("business.phone.display", ""));
        Assert.NotNull(Check("business.phone.display", "call me maybe"));
        Assert.Null(Check("business.phone.display", "(513) 319-4988"));
        Assert.NotNull(Check("social.facebook", "http://facebook.com/mopboss"));
        Assert.NotNull(Check("social.facebook", "javascript:alert(1)"));
        Assert.Null(Check("social.facebook", "https://facebook.com/mopboss"));
        Assert.NotNull(Check("business.addressVisibility", "everywhere"));
        Assert.Null(Check("business.addressVisibility", "city"));
        Assert.True(ContentSchema.SafeLinkTarget("/services"));
        Assert.True(ContentSchema.SafeLinkTarget("tel:+15133194988"));
        Assert.True(ContentSchema.SafeLinkTarget("mailto:hello@example.com"));
        Assert.False(ContentSchema.SafeLinkTarget("data:text/html,hi"));
    }

    [Fact]
    public void Announcements_need_a_message_a_safe_link_and_an_end_after_the_start()
    {
        static string? Check(object item) =>
            ContentSchema.Validate("announcements", JsonSerializer.SerializeToElement(new { items = new[] { item } })).Error;
        var ok = new { id = Guid.NewGuid(), message = "Holiday dates open", link = "quote", startsAt = "2026-12-01T05:00:00Z", endsAt = "2026-12-24T05:00:00Z" };
        Assert.Null(Check(ok));
        Assert.NotNull(Check(ok with { link = "https://evil.example" }));
        Assert.NotNull(Check(ok with { endsAt = "2026-11-01T05:00:00Z" }));
        Assert.NotNull(Check(ok with { message = "" }));
        Assert.NotNull(Check(new { ok.id, ok.message, ok.link, ok.startsAt, ok.endsAt, extra = "<script>" }));
    }

    [Fact]
    public async Task Drafts_stay_private_until_published_and_publishing_is_versioned_and_reversible()
    {
        var (factory, owner) = await SignedInAsync();
        await using var _ = factory;
        using var anon = factory.NewDevice();

        var saved = await owner.PutAsync("/api/admin/content/home/draft", new { body = Fields(("home.hero.intro.mobile", "Version one")), token = (string?)null });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var draft = (await Json(saved)).GetProperty("draft");
        Assert.Empty((await anon.Http.GetFromJsonAsync<JsonElement>("/api/content")).GetProperty("documents").EnumerateObject());

        var published = await owner.PostAsync("/api/admin/content/home/publish", new { token = draft.GetProperty("token").GetString() });
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        Assert.Equal("Published. Your website now shows these changes.", (await Json(published)).GetProperty("message").GetString());
        Assert.Equal(["home"], factory.Revalidator.Calls.Single());

        var live = await anon.Http.GetFromJsonAsync<JsonElement>("/api/content");
        Assert.Equal("Version one", live.GetProperty("documents").GetProperty("home").GetProperty("body").GetProperty("fields").GetProperty("home.hero.intro.mobile").GetString());
        Assert.DoesNotContain("Linda", live.GetRawText()); // no names or admin details

        // Second version; the website keeps showing v1 until it is published.
        var d2 = (await Json(await owner.PutAsync("/api/admin/content/home/draft", new { body = Fields(("home.hero.intro.mobile", "Version two")), token = (string?)null }))).GetProperty("draft");
        Assert.Contains("Version one", (await anon.Http.GetFromJsonAsync<JsonElement>("/api/content")).GetRawText());
        factory.Revalidator.Result = RevalidationResult.Failed;
        var p2 = await Json(await owner.PostAsync("/api/admin/content/home/publish", new { token = d2.GetProperty("token").GetString() }));
        Assert.Equal("pending", p2.GetProperty("website").GetString()); // honest when the refresh didn't land
        Assert.Contains("within 5 minutes", p2.GetProperty("message").GetString());

        var history = await owner.Http.GetFromJsonAsync<JsonElement>("/api/admin/content/home/history");
        Assert.Equal(["Published", "Superseded"], history.EnumerateArray().Select(h => h.GetProperty("state").GetString()).ToArray());
        var v1 = history[1].GetProperty("version").GetInt32();

        var restored = await Json(await owner.PostAsync($"/api/admin/content/home/history/{v1}/restore", new { token = (string?)null }));
        Assert.Equal("Version one", restored.GetProperty("draft").GetProperty("body").GetProperty("fields").GetProperty("home.hero.intro.mobile").GetString());
        Assert.Contains("Version two", (await anon.Http.GetFromJsonAsync<JsonElement>("/api/content")).GetRawText()); // restore only makes a draft

        var discard = await owner.PostAsync("/api/admin/content/home/discard", new { token = restored.GetProperty("draft").GetProperty("token").GetString() });
        Assert.True((await Json(discard)).GetProperty("draft").ValueKind == JsonValueKind.Null);
        Assert.Equal(4, factory.Db(db => db.AdminAuditEvents.Count(e => e.Action.StartsWith("content.")))); // 2 publishes, a restore, a discard
    }

    [Fact]
    public async Task Two_tabs_cannot_overwrite_each_other_and_a_draft_can_only_be_published_once()
    {
        var (factory, owner) = await SignedInAsync();
        await using var _ = factory;
        var first = (await Json(await owner.PutAsync("/api/admin/content/about/draft", new { body = Fields(("aboutPage.lead", "Tab one")), token = (string?)null }))).GetProperty("draft").GetProperty("token").GetString();

        // Tab two never saw the draft: it can't create a parallel one or overwrite it.
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PutAsync("/api/admin/content/about/draft", new { body = Fields(("aboutPage.lead", "Tab two")), token = (string?)null })).StatusCode);
        var second = (await Json(await owner.PutAsync("/api/admin/content/about/draft", new { body = Fields(("aboutPage.lead", "Tab one again")), token = first }))).GetProperty("draft").GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PutAsync("/api/admin/content/about/draft", new { body = Fields(("aboutPage.lead", "Stale")), token = first })).StatusCode);

        var publishes = await Task.WhenAll(
            owner.PostAsync("/api/admin/content/about/publish", new { token = second }),
            owner.PostAsync("/api/admin/content/about/publish", new { token = second }));
        Assert.Single(publishes, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(publishes, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, factory.Db(db => db.ContentRevisions.Count(r => r.State == RevisionState.Published)));
    }

    [Fact]
    public async Task Content_endpoints_need_sign_in_and_unknown_areas_are_refused()
    {
        var (factory, owner) = await SignedInAsync();
        await using var _ = factory;
        using var anon = factory.NewDevice();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/admin/content/home")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PutAsync("/api/admin/content/home/draft", new { body = Fields() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/admin/content/secrets")).StatusCode);
        var bad = await owner.PutAsync("/api/admin/content/home/draft", new { body = new { fields = new { home = "x" }, html = "<b>" } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var list = await owner.Http.GetFromJsonAsync<JsonElement>("/api/admin/content");
        Assert.Contains(list.EnumerateArray(), d => d.GetProperty("key").GetString() == "business");
    }

    [Fact]
    public async Task Publishing_works_with_only_the_least_privilege_grants()
    {
        var cs = await sql.NewMigratedDatabaseAsync();
        var (factory, owner) = await SignedInAsync(await sql.RuntimeLoginAsync(cs, expectedGrants: 18));
        await using var _ = factory;
        var d = (await Json(await owner.PutAsync("/api/admin/content/seo/draft", new { body = Fields(("seo.home.title", "Mop Boss")), token = (string?)null }))).GetProperty("draft");
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync("/api/admin/content/seo/publish", new { token = d.GetProperty("token").GetString() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/content")).StatusCode);
    }

    [Fact]
    public async Task Draft_previews_are_only_served_to_the_website_server_with_a_valid_signature()
    {
        var (factory, owner) = await SignedInAsync();
        await using var _ = factory;
        await owner.PutAsync("/api/admin/content/home/draft", new { body = Fields(("home.hero.intro.mobile", "Secret draft")), token = (string?)null });
        using var anon = factory.NewDevice();

        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/api/content/preview")).StatusCode);
        HttpRequestMessage Signed(long ts, string secret)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, "/api/content/preview");
            req.Headers.Add(SiteRevalidator.TimestampHeader, ts.ToString());
            req.Headers.Add(SiteRevalidator.SignatureHeader, SiteRevalidator.Sign(secret, ts.ToString(), ""));
            return req;
        }
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.Equal(HttpStatusCode.NotFound, (await anon.Http.SendAsync(Signed(now, "wrong-secret-0123456789abcdefghijklmn"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.Http.SendAsync(Signed(now - 600, AdminApiFactory.SharedSecret))).StatusCode); // too old
        var ok = await anon.Http.SendAsync(Signed(now, AdminApiFactory.SharedSecret));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("Secret draft", await ok.Content.ReadAsStringAsync());
        Assert.DoesNotContain("Secret draft", await (await anon.GetAsync("/api/content")).Content.ReadAsStringAsync());
    }

    [Fact]
    public void Refresh_requests_are_signed_and_settings_are_checked()
    {
        Assert.Equal(SiteRevalidator.Sign("s", "1", "{}"), SiteRevalidator.Sign("s", "1", "{}"));
        Assert.NotEqual(SiteRevalidator.Sign("s", "1", "{}"), SiteRevalidator.Sign("s", "2", "{}"));
        Assert.StartsWith("sha256=", SiteRevalidator.Sign("s", "1", "{}"));
        Assert.Contains(StartupValidation.ValidateSiteRefresh("Development", new SiteOptions { RevalidateUrl = "http://127.0.0.1:3000/hooks/revalidate" }), e => e.Contains("SharedSecret"));
        Assert.Contains(StartupValidation.ValidateSiteRefresh("Development", new SiteOptions { RevalidateUrl = "x", SharedSecret = new string('a', 40) }), e => e.Contains("absolute"));
        Assert.Contains(StartupValidation.ValidateSiteRefresh("Development", new SiteOptions { RevalidateUrl = "http://h/x", SharedSecret = "short" }), e => e.Contains("32"));
        Assert.Empty(StartupValidation.ValidateSiteRefresh("Development", new SiteOptions()));
        var dev = new SiteOptions { RevalidateUrl = "http://h/x", SharedSecret = "local-development-only-shared-secret-never-use-in-production" };
        Assert.Empty(StartupValidation.ValidateSiteRefresh("Development", dev));
        Assert.Contains(StartupValidation.ValidateSiteRefresh("Production", dev), e => e.Contains("local development value"));

        var app = Path.Combine(Path.GetTempPath(), "mb-app");
        Assert.Contains(StartupValidation.ValidateMedia("Production", new Media.MediaOptions(), app), e => e.Contains("required in Production"));
        Assert.Contains(StartupValidation.ValidateMedia("Production", new Media.MediaOptions { Root = Path.Combine(app, "wwwroot", "media") }, app), e => e.Contains("outside the application"));
        Assert.Contains(StartupValidation.ValidateMedia("Production", new Media.MediaOptions { Root = "media" }, app), e => e.Contains("absolute"));
        Assert.Empty(StartupValidation.ValidateMedia("Production", new Media.MediaOptions { Root = Path.Combine(Path.GetTempPath(), "mb-media") }, app));
        Assert.Empty(StartupValidation.ValidateMedia("Development", new Media.MediaOptions(), app));
    }
}
