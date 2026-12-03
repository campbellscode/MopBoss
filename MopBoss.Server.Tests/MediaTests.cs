using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImageMagick;
using Microsoft.Extensions.Options;
using MopBoss.Server.Media;
using MopBoss.Server.Tests.Support;

namespace MopBoss.Server.Tests;

/// <summary>
/// Photo handling: only real photos are accepted, they're re-encoded without metadata,
/// size limits apply before decoding, and nothing is public until the gallery is published.
/// </summary>
public class ImageProcessorTests
{
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "media", name));

    private static ImageProcessor Processor(MediaOptions? options = null) => new(Options.Create(options ?? new MediaOptions()));

    [Theory]
    [InlineData("photo-gps-rotated.jpg", ImageKind.Jpeg)]
    [InlineData("small-alpha.png", ImageKind.Png)]
    [InlineData("photo.webp", ImageKind.Webp)]
    public void Recognises_photos_by_their_content(string file, ImageKind kind) =>
        Assert.Equal(kind, ImageProcessor.Sniff(Fixture(file)));

    [Fact]
    public void Recognises_iphone_photos_and_nothing_else()
    {
        byte[] Ftyp(string brand) => [0, 0, 0, 24, .. "ftyp"u8.ToArray(), .. System.Text.Encoding.ASCII.GetBytes(brand), 0, 0, 0, 0];
        Assert.Equal(ImageKind.Heic, ImageProcessor.Sniff(Ftyp("heic")));
        Assert.Equal(ImageKind.Heic, ImageProcessor.Sniff(Ftyp("mif1")));
        Assert.Null(ImageProcessor.Sniff(Ftyp("isom"))); // MP4 video
        Assert.Null(ImageProcessor.Sniff(Fixture("svg-renamed.jpg")));
        Assert.Null(ImageProcessor.Sniff("GIF89a"u8));
        Assert.Null(ImageProcessor.Sniff("PK\u0003\u0004"u8));
        Assert.Null(ImageProcessor.Sniff("%PDF-1.7"u8));
        Assert.Null(ImageProcessor.Sniff([]));
    }

    [Fact]
    public void The_library_can_read_iphone_photos() =>
        Assert.Contains(MagickNET.SupportedFormats, f => f.Format == MagickFormat.Heic && f.SupportsReading);

    [Fact]
    public async Task Strips_location_and_camera_details_and_applies_the_rotation()
    {
        var result = await Processor().ProcessAsync(Fixture("photo-gps-rotated.jpg"), default);

        Assert.Equal((1200, 1800), (result.Width, result.Height)); // EXIF orientation 6 applied
        Assert.Equal([480, 960, 1200], result.Variants.Select(v => v.Width));
        foreach (var (width, webp) in result.Variants)
        {
            Assert.Equal(ImageKind.Webp, ImageProcessor.Sniff(webp));
            using var image = new MagickImage(webp);
            Assert.Equal((uint)width, image.Width);
            Assert.Null(image.GetExifProfile());
            Assert.Null(image.GetXmpProfile());
            Assert.True(string.IsNullOrEmpty(image.Comment));
            Assert.DoesNotContain("TestCam", System.Text.Encoding.Latin1.GetString(webp));
        }
    }

    [Fact]
    public async Task Keeps_small_photos_at_their_own_size()
    {
        var result = await Processor().ProcessAsync(Fixture("small-alpha.png"), default);
        Assert.Equal([300], result.Variants.Select(v => v.Width));
    }

    [Theory]
    [InlineData("svg-renamed.jpg")]
    [InlineData("truncated.jpg")]
    public async Task Refuses_disguised_and_damaged_files(string file)
    {
        var ex = await Assert.ThrowsAsync<MediaRejectedException>(() => Processor().ProcessAsync(Fixture(file), default));
        Assert.Equal(ImageProcessor.NotAPhoto, ex.Message);
    }

    [Theory]
    [InlineData("bomb-11000x11000.png", ImageProcessor.TooManyPixels)] // our pixel budget, from the header
    [InlineData("bomb-20000x20000.png", ImageProcessor.NotAPhoto)] // the decoder's own side limit
    public async Task Refuses_decompression_bombs_before_decoding(string file, string message)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<MediaRejectedException>(() => Processor().ProcessAsync(Fixture(file), default));
        Assert.Equal(message, ex.Message);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(5), "rejected without decoding the pixels");
    }

    [Fact]
    public async Task Refuses_files_over_the_size_limit_before_reading_them()
    {
        var ex = await Assert.ThrowsAsync<MediaRejectedException>(() =>
            Processor(new MediaOptions { MaxUploadBytes = 1000 }).ProcessAsync(Fixture("photo-gps-rotated.jpg"), default));
        Assert.Contains("too large", ex.Message);
    }

    [Fact]
    public void ImageMagick_is_locked_down_to_photo_formats()
    {
        _ = Processor(); // applies the policy
        var svg = """<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><rect width="10" height="10"/></svg>"""u8.ToArray();
        Assert.ThrowsAny<MagickException>(() => new MagickImage(svg, new MagickReadSettings { Format = MagickFormat.Svg }));
        Assert.ThrowsAny<MagickException>(() => new MagickImage("%!PS-Adobe-3.0\n"u8.ToArray(), new MagickReadSettings { Format = MagickFormat.Ps }));
        Assert.ThrowsAny<MagickException>(() => new MagickImage(MagickColors.Pink, 4, 4)); // no built-in generators
        using var image = new MagickImage(Fixture("photo.webp"));
        Assert.ThrowsAny<MagickException>(() => image.ToByteArray(MagickFormat.Png)); // only WebP is written
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Users\\linda\\Pictures\\kitchen.jpg", "kitchen.jpg")]
    [InlineData("<script>.jpg", "script.jpg")]
    [InlineData("", "photo")]
    public void Keeps_only_a_clean_file_name(string name, string expected) =>
        Assert.Equal(expected, MediaController.CleanName(name));
}

[Collection(SqlServerCollection.Name)]
public class MediaLibraryTests(SqlServerFixture sql)
{
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "media", name));
    private static async Task<JsonElement> Json(HttpResponseMessage res) => await res.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<(AdminApiFactory, AdminClient)> SignedInAsync()
    {
        var factory = new AdminApiFactory(await sql.NewMigratedDatabaseAsync());
        var device = factory.NewDevice();
        await AdminFlows.ProvisionOwnerAsync(factory, device);
        return (factory, device);
    }

    private static async Task<JsonElement> UploadAsync(AdminClient owner, string file = "photo-gps-rotated.jpg")
    {
        var res = await owner.UploadAsync("/api/admin/media", file, Fixture(file));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await Json(res);
    }

    private static async Task<JsonElement> ConfirmAsync(AdminClient owner, JsonElement photo, string alt = "Clean kitchen counter")
    {
        var res = await owner.SendAsync(new HttpMethod("PATCH"), $"/api/admin/media/{photo.GetProperty("id")}",
            new { altText = alt, permissionConfirmed = true, token = photo.GetProperty("token").GetString() });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await Json(res);
    }

    private static object Gallery(params (JsonElement Before, JsonElement After)[] pairs) => new
    {
        items = pairs.Select(p => new
        {
            id = Guid.NewGuid(),
            category = "Kitchens",
            before = p.Before.GetProperty("id").GetGuid(),
            after = p.After.GetProperty("id").GetGuid(),
            caption = "Deep clean",
        }).ToArray(),
    };

    private static async Task<HttpResponseMessage> PublishGalleryAsync(AdminClient owner, object body)
    {
        var saved = await owner.PutAsync("/api/admin/content/gallery/draft", new { body, token = (string?)null });
        if (saved.StatusCode != HttpStatusCode.OK) return saved;
        var token = (await Json(saved)).GetProperty("draft").GetProperty("token").GetString();
        return await owner.PostAsync("/api/admin/content/gallery/publish", new { token });
    }

    [Fact]
    public async Task Uploads_are_private_until_the_gallery_is_published()
    {
        var (factory, owner) = await SignedInAsync();
        using var _ = factory;
        var before = await UploadAsync(owner);
        var after = await UploadAsync(owner, "photo.webp");
        var src = before.GetProperty("src").GetString()!;
        Assert.Matches("^/media/[A-Za-z0-9_-]{22}$", src);

        using var visitor = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"{src}/480.webp")).StatusCode);
        var adminView = await owner.GetAsync($"{src}/480.webp");
        Assert.Equal(HttpStatusCode.OK, adminView.StatusCode);
        Assert.Contains("no-store", adminView.Headers.CacheControl!.ToString());

        // Publishing needs a description and the customer's permission for every photo.
        var refused = await PublishGalleryAsync(owner, Gallery((before, after)));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("Describe each photo", (await Json(refused)).GetProperty("detail").GetString());

        await ConfirmAsync(owner, await Json(await owner.GetAsync("/api/admin/media")).ContinueWith(t => t.Result.EnumerateArray().First(p => p.GetProperty("id").GetGuid() == before.GetProperty("id").GetGuid())));
        var list = await Json(await owner.GetAsync("/api/admin/media"));
        await ConfirmAsync(owner, list.EnumerateArray().First(p => p.GetProperty("id").GetGuid() == after.GetProperty("id").GetGuid()), "Shiny floor");

        var draftToken = (await Json(await owner.GetAsync("/api/admin/content/gallery"))).GetProperty("draft").GetProperty("token").GetString();
        var published = await owner.PostAsync("/api/admin/content/gallery/publish", new { token = draftToken });
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);

        var publicView = await visitor.GetAsync($"{src}/480.webp");
        Assert.Equal(HttpStatusCode.OK, publicView.StatusCode);
        Assert.Equal("image/webp", publicView.Content.Headers.ContentType!.MediaType);
        Assert.Contains("public", publicView.Headers.CacheControl!.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"{src}/333.webp")).StatusCode);

        // The website's content feed carries the address, size and description.
        var feed = await Json(await visitor.GetAsync("/api/content"));
        var media = feed.GetProperty("media").GetProperty(before.GetProperty("id").GetString()!);
        Assert.Equal(src, media.GetProperty("src").GetString());
        Assert.Equal("Clean kitchen counter", media.GetProperty("alt").GetString());
        Assert.Equal(1200, media.GetProperty("width").GetInt32());
    }

    [Fact]
    public async Task Rejected_uploads_store_nothing()
    {
        var (factory, owner) = await SignedInAsync();
        using var _ = factory;
        var res = await owner.UploadAsync("/api/admin/media", "evil.jpg", Fixture("svg-renamed.jpg"));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(0, factory.Db(db => db.MediaAssets.Count()));
        Assert.Empty(Directory.Exists(factory.MediaRoot) ? Directory.EnumerateFiles(factory.MediaRoot, "*", SearchOption.AllDirectories) : []);
    }

    [Fact]
    public async Task Photos_in_use_cannot_be_archived_and_archived_photos_cannot_be_used()
    {
        var (factory, owner) = await SignedInAsync();
        using var _ = factory;
        var a = await UploadAsync(owner);
        var b = await UploadAsync(owner, "photo.webp");
        var saved = await owner.PutAsync("/api/admin/content/gallery/draft", new { body = Gallery((a, b)), token = (string?)null });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var refused = await owner.PostAsync($"/api/admin/media/{a.GetProperty("id")}/archive", new { token = a.GetProperty("token").GetString() });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        var c = await UploadAsync(owner, "small-alpha.png");
        var archived = await owner.PostAsync($"/api/admin/media/{c.GetProperty("id")}/archive", new { token = c.GetProperty("token").GetString() });
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        var draftToken = (await Json(saved)).GetProperty("draft").GetProperty("token").GetString();
        var usesArchived = await owner.PutAsync("/api/admin/content/gallery/draft", new { body = Gallery((a, c)), token = draftToken });
        Assert.Equal(HttpStatusCode.BadRequest, usesArchived.StatusCode);
    }

    [Fact]
    public async Task Replacing_a_photo_gives_it_a_new_address_and_retires_the_old_one()
    {
        var (factory, owner) = await SignedInAsync();
        using var _ = factory;
        var photo = await UploadAsync(owner);
        var oldSrc = photo.GetProperty("src").GetString()!;
        var res = await owner.UploadAsync($"/api/admin/media/{photo.GetProperty("id")}/replace", "new.webp", Fixture("photo.webp"),
            new Dictionary<string, string> { ["token"] = photo.GetProperty("token").GetString()!, ["permissionConfirmed"] = "true" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var replaced = await Json(res);
        Assert.NotEqual(oldSrc, replaced.GetProperty("src").GetString());
        Assert.Equal(photo.GetProperty("id").GetGuid(), replaced.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"{oldSrc}/480.webp")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"{replaced.GetProperty("src").GetString()}/800.webp")).StatusCode);
    }

    [Fact]
    public async Task Reviews_can_be_drafted_but_go_live_only_with_permission()
    {
        var (factory, owner) = await SignedInAsync();
        using var _ = factory;
        var review = new { id = Guid.NewGuid(), quote = "Spotless!", firstName = "Dana", neighborhood = "Hyde Park", date = "March 2026", permission = false };
        var saved = await owner.PutAsync("/api/admin/content/testimonials/draft", new { body = new { items = new[] { review } }, token = (string?)null });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var token = (await Json(saved)).GetProperty("draft").GetProperty("token").GetString();
        var refused = await owner.PostAsync("/api/admin/content/testimonials/publish", new { token });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("permission", (await Json(refused)).GetProperty("detail").GetString());

        var allowed = await owner.PutAsync("/api/admin/content/testimonials/draft",
            new { body = new { items = new[] { review with { permission = true } } }, token });
        token = (await Json(allowed)).GetProperty("draft").GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync("/api/admin/content/testimonials/publish", new { token })).StatusCode);
    }

    [Fact]
    public async Task Library_and_uploads_need_sign_in()
    {
        var (factory, _) = await SignedInAsync();
        using var __ = factory;
        using var stranger = factory.NewDevice();
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/admin/media")).StatusCode);
        var upload = await stranger.UploadAsync("/api/admin/media", "a.jpg", Fixture("photo-gps-rotated.jpg"));
        Assert.True(upload.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest);
        Assert.Equal(0, factory.Db(db => db.MediaAssets.Count()));
    }
}

public class GalleryAndReviewSchemaTests
{
    private static Content.ValidationOutcome Validate(string key, object body) =>
        Content.ContentSchema.Validate(key, JsonSerializer.SerializeToElement(body));

    private static object Pair(string category = "Kitchens", Guid? before = null, Guid? after = null, string caption = "") => new
    {
        items = new[] { new { id = Guid.NewGuid(), category, before = before ?? Guid.NewGuid(), after = after ?? Guid.NewGuid(), caption } },
    };

    [Fact]
    public void Gallery_pairs_need_two_different_photos_a_known_room_and_a_short_caption()
    {
        Assert.True(Validate("gallery", Pair()).Ok);
        Assert.False(Validate("gallery", Pair(category: "Garage")).Ok);
        var same = Guid.NewGuid();
        Assert.Contains("two different photos", Validate("gallery", Pair(before: same, after: same)).Error);
        Assert.False(Validate("gallery", Pair(caption: new string('x', 81))).Ok);
        Assert.False(Validate("gallery", new { items = new[] { new { id = Guid.NewGuid(), category = "Kitchens", before = "x", after = "y", caption = "" } } }).Ok);
        Assert.False(Validate("gallery", new { items = Array.Empty<object>(), extra = 1 }).Ok);
    }

    [Fact]
    public void Reviews_need_words_and_a_first_name_and_nothing_else()
    {
        object Review(string quote = "Great", string firstName = "Dana", object? extra = null) => new
        {
            items = new[] { extra ?? new { id = Guid.NewGuid(), quote, firstName, neighborhood = "", date = "", permission = true } },
        };
        Assert.True(Validate("testimonials", Review()).Ok);
        Assert.False(Validate("testimonials", Review(quote: "")).Ok);
        Assert.False(Validate("testimonials", Review(quote: new string('x', 401))).Ok);
        Assert.False(Validate("testimonials", Review(firstName: "")).Ok);
        Assert.False(Validate("testimonials", Review(extra: new { id = Guid.NewGuid(), quote = "x", firstName = "y", email = "dana@example.com" })).Ok);
    }
}
