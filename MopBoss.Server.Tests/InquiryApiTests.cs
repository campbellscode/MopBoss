using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MopBoss.Server.Data;
using MopBoss.Server.Notifications;
using MopBoss.Server.Quotes;
using MopBoss.Server.Tests.Support;

namespace MopBoss.Server.Tests;

/// <summary>
/// The API pipeline over EF Core in-memory with the worker switched off. In-memory does
/// not enforce unique indexes, check constraints or transactions; those behaviours are
/// covered against real SQL Server in SqlServerTests.
/// </summary>
public sealed class QuoteApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = Guid.NewGuid().ToString();
    public FakeNotifier Notifier { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:MopBoss", "Server=unused.invalid;Database=MopBossTest_InMemory");
        builder.UseSetting("Site:AllowedOrigins:0", "https://mopboss.test");
        builder.UseSetting("Notifications:WorkerEnabled", "false");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<MopBossDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<MopBossDbContext>>();
            services.AddDbContext<MopBossDbContext>(o => o.UseInMemoryDatabase(_dbName));
            services.RemoveAll<IQuoteNotifier>();
            services.AddSingleton<IQuoteNotifier>(Notifier);
        });
    }

    public T Query<T>(Func<MopBossDbContext, T> query)
    {
        using var scope = Services.CreateScope();
        return query(scope.ServiceProvider.GetRequiredService<MopBossDbContext>());
    }
}

public class InquiryApiTests : IDisposable
{
    private readonly QuoteApiFactory _factory = new();
    private readonly HttpClient _client;

    public InquiryApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private Task<HttpResponseMessage> Post(object payload, Guid? key = null, bool withKey = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/inquiries") { Content = JsonContent.Create(payload) };
        if (withKey) request.Headers.Add(InquiriesController.IdempotencyHeader, (key ?? Guid.NewGuid()).ToString());
        return _client.SendAsync(request);
    }

    private static async Task<string> ReferenceOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<InquiriesController.InquiryAccepted>())!.Reference;

    [Fact]
    public async Task Stores_the_inquiry_and_queues_the_email_without_sending_it_inline()
    {
        var response = await Post(Payloads.Valid(email: "dana@example.com", preferredContact: "Text"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var reference = await ReferenceOf(response);
        Assert.Matches(@"^MB-[23456789ABCDEFGHJKMNPQRSTUVWXYZ]{6}$", reference);

        var stored = _factory.Query(db => db.QuoteRequests.Single());
        Assert.Equal(reference, stored.Reference);
        Assert.Equal(QuoteStatus.New, stored.Status);
        Assert.Equal(stored.CreatedAtUtc, stored.UpdatedAtUtc);
        Assert.Equal(TimeSpan.Zero, stored.CreatedAtUtc.Offset);
        Assert.Equal("Dana Smith", stored.Name);
        Assert.Equal("(513) 555-0100", stored.Phone);
        Assert.Equal("dana@example.com", stored.Email);
        Assert.Equal("Text", stored.PreferredContact);
        Assert.Equal("Cincinnati 45202", stored.Location);
        Assert.Equal("deep", stored.ServiceKey);
        Assert.Equal("Deep Cleaning", stored.Service);
        Assert.Equal("Three bedrooms and two cats. Mornings work best.", stored.Notes);
        // Nothing about the home's size, price or a booking is collected any more.
        Assert.Null(stored.Property);
        Assert.Null(stored.Bedrooms);
        Assert.Null(stored.QuotedPrice);
        Assert.Null(stored.WalkthroughAtUtc);
        Assert.Null(stored.ScheduledForUtc);

        var outbox = _factory.Query(db => db.NotificationOutbox.Single());
        Assert.Equal(stored.Id, outbox.QuoteRequestId);
        Assert.Equal(NotificationStatus.Pending, outbox.Status);
        Assert.Equal(0, outbox.Attempts);
        Assert.Equal(0, _factory.Notifier.Calls); // delivery is the worker's job
    }

    [Fact]
    public async Task Stores_how_often_for_residential_cleaning_and_refuses_answers_not_on_the_list()
    {
        var response = await Post(Payloads.Valid(serviceKey: "residential", service: "Residential Cleaning", frequency: "Every two weeks"));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var stored = _factory.Query(db => db.QuoteRequests.Single());
        Assert.Equal("residential", stored.ServiceKey);
        Assert.Equal("Every two weeks", stored.Frequency);
        Assert.Null(stored.Property); // still a contact-form inquiry, not the earlier quote form

        var refused = await Post(Payloads.Valid(serviceKey: "residential", frequency: "Daily"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task Requires_an_idempotency_key()
    {
        var missing = await Post(Payloads.Valid(), withKey: false);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("Idempotency-Key", await missing.Content.ReadAsStringAsync());
        Assert.Equal(0, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Fact]
    public async Task Replays_a_retry_with_the_same_key_instead_of_storing_it_twice()
    {
        var key = Guid.NewGuid();
        var first = await Post(Payloads.Valid(), key);
        var retry = await Post(Payloads.Valid(), key);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(await ReferenceOf(first), await ReferenceOf(retry));
        Assert.Equal(1, _factory.Query(db => db.QuoteRequests.Count()));
        Assert.Equal(1, _factory.Query(db => db.NotificationOutbox.Count()));
    }

    [Fact]
    public async Task Refuses_a_key_reused_for_a_different_request()
    {
        var key = Guid.NewGuid();
        await Post(Payloads.Valid(), key);
        var conflict = await Post(Payloads.Valid(name: "Somebody Else"), key);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, conflict.StatusCode);
        Assert.Equal(1, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Fact]
    public async Task Treats_an_identical_request_moments_later_as_the_same_request()
    {
        var first = await Post(Payloads.Valid());
        var resubmit = await Post(Payloads.Valid()); // new key, same details

        Assert.Equal(HttpStatusCode.OK, resubmit.StatusCode);
        Assert.Equal(await ReferenceOf(first), await ReferenceOf(resubmit));
        Assert.Equal(1, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Theory]
    [InlineData("Call", "phone")]
    [InlineData("Text", "phone")]
    public async Task Calling_or_texting_needs_a_phone_number(string method, string field)
    {
        var response = await Post(Payloads.Valid(phone: null, email: "dana@example.com", preferredContact: method));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains($"\"{field}\"", body);
        Assert.Contains("phone number is needed", body);
        Assert.Equal(0, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Fact]
    public async Task Email_as_the_preferred_method_needs_an_email_address()
    {
        var missing = await Post(Payloads.Valid(email: null, preferredContact: "Email"));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("email address is needed", await missing.Content.ReadAsStringAsync());

        var ok = await Post(Payloads.Valid(phone: null, email: "dana@example.com", preferredContact: "Email"));
        Assert.Equal(HttpStatusCode.Accepted, ok.StatusCode);
        Assert.Equal("Email", _factory.Query(db => db.QuoteRequests.Single().PreferredContact));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Fax")]
    [InlineData("call")]
    [InlineData("0")]
    public async Task Rejects_a_preferred_method_other_than_call_text_or_email(string method)
    {
        var response = await Post(Payloads.Valid(email: "dana@example.com", preferredContact: method));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("preferredContact", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Theory]
    [InlineData("", "(513) 555-0100", null, "Mason", "Hello")] // no name
    [InlineData("Dana", "(513) 555-0100", "dana@", "Mason", "Hello")] // incomplete email
    [InlineData("Dana", "555-0100", null, "Mason", "Hello")] // too few digits
    [InlineData("Dana", "(513) 555-0100", null, "", "Hello")] // no location
    [InlineData("Dana", "(513) 555-0100", null, " - ", "Hello")] // location without letters or digits
    [InlineData("Dana", "(513) 555-0100", null, "Mason", "  ")] // no message
    [InlineData("Dana\r\nBcc: x@evil.test", "(513) 555-0100", null, "Mason", "Hello")] // header injection
    public async Task Applies_the_same_field_rules_as_the_website(
        string name, string? phone, string? email, string location, string message)
    {
        var response = await Post(Payloads.Valid(name, phone, email, location, message: message));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Fact]
    public async Task Refuses_the_retired_quote_form_body_and_the_old_address()
    {
        var oldBody = new
        {
            service = "Deep Cleaning",
            serviceKey = "deep",
            property = "House",
            bedrooms = 2,
            bathrooms = 1,
            squareFeet = "1,000 to 2,000",
            frequency = "Weekly",
            contact = new { name = "Dana", phone = "(513) 555-0100", zip = "45202" },
            notes = "",
            website = "",
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(oldBody)).StatusCode);

        using var old = new HttpRequestMessage(HttpMethod.Post, "/api/quote") { Content = JsonContent.Create(Payloads.Valid()) };
        old.Headers.Add(InquiriesController.IdempotencyHeader, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(old)).StatusCode);
        Assert.Equal(0, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Fact]
    public async Task Accepts_other_or_not_sure_as_the_service()
    {
        var response = await Post(Payloads.Valid(service: "anything the page said", serviceKey: InquiryDto.NotSureKey));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var stored = _factory.Query(db => db.QuoteRequests.Single());
        Assert.Equal(InquiryDto.NotSureKey, stored.ServiceKey);
        Assert.Equal(InquiryDto.NotSureName, stored.Service);
    }

    [Theory]
    [InlineData("window-washing")] // the id is authoritative; the name is only what the visitor saw
    [InlineData("")]
    public async Task Rejects_services_the_website_does_not_offer(string serviceKey)
    {
        var response = await Post(Payloads.Valid(service: "Window Washing", serviceKey: serviceKey));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("serviceKey", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Fact]
    public async Task Silently_drops_honeypot_submissions()
    {
        var response = await Post(Payloads.Valid(website: "spam.example"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(0, _factory.Query(db => db.QuoteRequests.Count()));
        Assert.Equal(0, _factory.Query(db => db.NotificationOutbox.Count()));
    }

    [Fact]
    public async Task Limits_each_client_to_five_requests_per_window()
    {
        for (var i = 0; i < RateLimits.InquiryPermitLimit; i++)
            Assert.True((await Post(Payloads.Valid(name: $"Person {i}"))).IsSuccessStatusCode);

        var blocked = await Post(Payloads.Valid(name: "One Too Many"));

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal(RateLimits.InquiryPermitLimit, _factory.Query(db => db.QuoteRequests.Count()));
    }

    [Theory]
    [InlineData("https://mopboss.test", true)]
    [InlineData("https://elsewhere.test", false)]
    public async Task Allows_browser_calls_only_from_the_site(string origin, bool allowed)
    {
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/inquiries");
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type,idempotency-key");

        var response = await _client.SendAsync(preflight);

        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
