using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using MopBoss.Server.Content;
using MopBoss.Server.Quotes;
using MopBoss.Server.Tests.Support;

namespace MopBoss.Server.Tests;

/// <summary>
/// Services are a published list with stable ids. Quote requests are checked against what's
/// published on the server, keep the name they were made with, and a service switched off
/// while someone is filling in the form gets a clear answer with the current list.
/// </summary>
public class ServiceCatalogTests : IDisposable
{
    private readonly QuoteApiFactory _factory = new();
    private readonly HttpClient _client;

    public ServiceCatalogTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    internal static JsonObject Item(string key, string name, bool offered = true) => new()
    {
        ["key"] = key,
        ["name"] = name,
        ["offered"] = offered,
        ["summary"] = $"{name} summary.",
        ["tagline"] = "",
        ["description"] = "",
        ["goodFor"] = new JsonArray(),
        ["quoteHint"] = "Hint",
        ["icon"] = "home",
        ["ground"] = "white",
        ["inclusions"] = new JsonArray(),
        ["pricing"] = "",
    };

    private static JsonObject Defaults(Func<CatalogService, JsonObject>? map = null) => new()
    {
        ["items"] = new JsonArray(QuoteCatalog.Default.DefaultServices
            .Select(s => (JsonNode)(map?.Invoke(s) ?? Item(s.Key, s.Name))).ToArray()),
    };

    private void Publish(JsonObject body)
    {
        var outcome = ContentSchema.Validate(ContentSchema.Services, JsonDocument.Parse(body.ToJsonString()).RootElement);
        Assert.True(outcome.Ok, outcome.Error);
        _factory.Query(db =>
        {
            foreach (var old in db.ContentRevisions.Where(r => r.DocumentKey == ContentSchema.Services && r.State == RevisionState.Published))
                old.State = RevisionState.Superseded;
            db.ContentRevisions.Add(new ContentRevision
            {
                DocumentKey = ContentSchema.Services,
                Version = db.ContentRevisions.Count(r => r.DocumentKey == ContentSchema.Services) + 1,
                State = RevisionState.Published,
                BodyJson = outcome.CanonicalJson!,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                PublishedAtUtc = DateTimeOffset.UtcNow,
            });
            return db.SaveChanges();
        });
    }

    private Task<HttpResponseMessage> Post(object payload, Guid? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/inquiries") { Content = JsonContent.Create(payload) };
        request.Headers.Add(InquiriesController.IdempotencyHeader, (key ?? Guid.NewGuid()).ToString());
        return _client.SendAsync(request);
    }

    [Fact]
    public async Task Stores_the_service_id_and_its_name()
    {
        Assert.Equal(HttpStatusCode.Accepted, (await Post(Payloads.Valid())).StatusCode);
        var stored = _factory.Query(db => db.QuoteRequests.Single());
        Assert.Equal(("deep", "Deep Cleaning"), (stored.ServiceKey, stored.Service));
    }

    [Theory]
    [InlineData("not-a-service", "Deep Cleaning")]
    [InlineData("", "Deep Cleaning")] // the contact form always sends the id
    public async Task Rejects_services_the_website_never_listed(string key, string name)
    {
        var response = await Post(Payloads.Valid(service: name, serviceKey: key));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Fact]
    public async Task Uses_the_published_name_not_the_one_the_page_sent()
    {
        Publish(Defaults(s => Item(s.Key, s.Key == "deep" ? "Deep Clean Plus" : s.Name)));
        Assert.Equal(HttpStatusCode.Accepted, (await Post(Payloads.Valid(service: "Deep Cleaning", serviceKey: "deep"))).StatusCode);
        Assert.Equal("Deep Clean Plus", _factory.Query(db => db.QuoteRequests.Single()).Service);
    }

    [Fact]
    public async Task Earlier_requests_keep_the_name_they_were_made_with()
    {
        Assert.Equal(HttpStatusCode.Accepted, (await Post(Payloads.Valid())).StatusCode);
        Publish(Defaults(s => Item(s.Key, s.Key == "deep" ? "Deep Clean Plus" : s.Name)));
        Assert.Equal("Deep Cleaning", _factory.Query(db => db.QuoteRequests.Single()).Service);
    }

    [Fact]
    public async Task A_service_switched_off_while_filling_in_the_form_gets_the_current_list_and_stores_nothing()
    {
        Publish(Defaults(s => Item(s.Key, s.Name, offered: s.Key != "deep")));
        var response = await Post(Payloads.Valid());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("service-unavailable", problem.GetProperty("code").GetString());
        var offered = problem.GetProperty("services").EnumerateArray().Select(s => s.GetProperty("key").GetString()).ToArray();
        Assert.DoesNotContain("deep", offered);
        Assert.Equal(QuoteCatalog.Default.DefaultServices.Count - 1, offered.Length);
        Assert.Equal(0, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Fact]
    public async Task A_service_removed_from_the_list_is_not_offered_rather_than_unknown()
    {
        Publish(new JsonObject { ["items"] = new JsonArray(Item("residential", "Residential Cleaning")) });
        Assert.Equal(HttpStatusCode.Conflict, (await Post(Payloads.Valid())).StatusCode);
    }

    [Fact]
    public async Task A_retry_of_a_stored_request_is_still_a_replay_after_the_service_is_switched_off()
    {
        var key = Guid.NewGuid();
        var first = await Post(Payloads.Valid(), key);
        Publish(Defaults(s => Item(s.Key, s.Name, offered: s.Key != "deep")));
        var retry = await Post(Payloads.Valid(), key);

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal((await first.Content.ReadFromJsonAsync<InquiriesController.InquiryAccepted>())!.Reference,
            (await retry.Content.ReadFromJsonAsync<InquiriesController.InquiryAccepted>())!.Reference);
        Assert.Equal(1, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Fact]
    public async Task Other_or_not_sure_is_accepted_whatever_is_published()
    {
        Publish(new JsonObject { ["items"] = new JsonArray(Item("residential", "Residential Cleaning")) });
        var response = await Post(Payloads.Valid(serviceKey: Quotes.InquiryDto.NotSureKey, service: null));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(Quotes.InquiryDto.NotSureName, _factory.Query(db => db.QuoteRequests.Single()).Service);
    }

    // ------------------------------------------------------------------ schema

    private static ValidationOutcome Validate(JsonObject body) =>
        ContentSchema.Validate(ContentSchema.Services, JsonDocument.Parse(body.ToJsonString()).RootElement);

    private static JsonObject With(params JsonObject[] items) => new() { ["items"] = new JsonArray(items) };

    [Fact]
    public void The_built_in_services_are_a_valid_list() => Assert.True(Validate(Defaults()).Ok);

    [Fact]
    public void Rejects_lists_customers_cannot_use()
    {
        Assert.Contains("at least one", Validate(With(Item("deep", "Deep", offered: false))).Error);
        Assert.Contains("same id", Validate(With(Item("deep", "A"), Item("deep", "B"))).Error);
        Assert.Contains("called", Validate(With(Item("a1", "Deep"), Item("b1", "deep"))).Error);
        Assert.False(Validate(With(Item("Not A Key!", "Deep"))).Ok);
        Assert.False(Validate(With(Item(Quotes.InquiryDto.NotSureKey, "Other"))).Ok); // reserved for "Other / Not sure"
        Assert.False(Validate(new JsonObject { ["items"] = new JsonArray() }).Ok);
    }

    [Fact]
    public void Rejects_unknown_properties_bad_choices_and_overlong_text()
    {
        var extra = Item("deep", "Deep");
        extra["html"] = "<b>x</b>";
        Assert.False(Validate(With(extra)).Ok);

        var icon = Item("deep", "Deep");
        icon["icon"] = "javascript:alert(1)";
        Assert.False(Validate(With(icon)).Ok);

        Assert.False(Validate(With(Item("deep", new string('a', 41)))).Ok);

        var multiline = Item("deep", "Deep");
        multiline["summary"] = "one\ntwo";
        Assert.False(Validate(With(multiline)).Ok);

        var many = Item("deep", "Deep");
        many["goodFor"] = new JsonArray("a", "b", "c", "d", "e");
        Assert.False(Validate(With(many)).Ok);
    }
}
