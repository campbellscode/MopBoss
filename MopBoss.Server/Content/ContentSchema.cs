using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MopBoss.Server.Content;

public sealed record FieldDef(string Path, string Label, string Type, int Max, string[] Options);

public sealed record ValidationOutcome(bool Ok, string? Error, string? CanonicalJson)
{
    public static ValidationOutcome Fail(string error) => new(false, error, null);
}

/// <summary>
/// Validates website content against mopboss.client/src/content/editable.json (embedded at
/// build, the same file the editor and the site use) plus the structured documents defined
/// here. Only known fields, only the allowed types and lengths, no HTML or script anywhere,
/// links only to the site's own pages, phone numbers and email addresses.
/// </summary>
public static partial class ContentSchema
{
    public const string Announcements = "announcements";
    public const string Services = "services";
    public const string Gallery = "gallery";
    public const string Testimonials = "testimonials";
    private static readonly Lazy<Dictionary<string, (string Label, Dictionary<string, FieldDef> Fields)>> Fields = new(Load);

    /// <summary>Documents made of structured lists, validated in code.</summary>
    public static readonly Dictionary<string, string> Structured = new()
    {
        [Services] = "Services",
        [Gallery] = "Before & after photos",
        [Testimonials] = "Reviews",
        [Announcements] = "Announcements",
    };

    public static IEnumerable<(string Key, string Label)> Documents =>
        Fields.Value.Select(d => (d.Key, d.Value.Label)).Concat(Structured.Select(s => (s.Key, s.Value)));

    public static bool IsKnown(string key) => Fields.Value.ContainsKey(key) || Structured.ContainsKey(key);

    public static IReadOnlyDictionary<string, FieldDef> FieldsOf(string key) =>
        Fields.Value.TryGetValue(key, out var d) ? d.Fields : new Dictionary<string, FieldDef>();

    private static Dictionary<string, (string, Dictionary<string, FieldDef>)> Load()
    {
        using var stream = typeof(ContentSchema).Assembly.GetManifestResourceStream("editable.json")
            ?? throw new InvalidOperationException("Embedded editable.json is missing.");
        using var doc = JsonDocument.Parse(stream);
        var result = new Dictionary<string, (string, Dictionary<string, FieldDef>)>(StringComparer.Ordinal);
        foreach (var d in doc.RootElement.GetProperty("documents").EnumerateObject())
        {
            var fields = new Dictionary<string, FieldDef>(StringComparer.Ordinal);
            foreach (var section in d.Value.GetProperty("sections").EnumerateArray())
                foreach (var f in section.GetProperty("fields").EnumerateArray())
                {
                    var def = new FieldDef(
                        f.GetProperty("path").GetString()!, f.GetProperty("label").GetString()!, f.GetProperty("type").GetString()!,
                        f.TryGetProperty("max", out var max) ? max.GetInt32() : 254,
                        f.TryGetProperty("options", out var o) ? o.EnumerateArray().Select(x => x.GetString()!).ToArray() : []);
                    fields[def.Path] = def;
                }
            result[d.Name] = (d.Value.GetProperty("label").GetString()!, fields);
        }
        return result;
    }

    /// <summary>
    /// For restoring an earlier version: keeps only the fields that can still be edited, so
    /// retired fields (such as the online-quote wording replaced by the contact-first paths)
    /// never come back, while everything else in that version is restored. Returns the body
    /// unchanged for structured documents and anything not in the expected shape (validation
    /// then decides), and how many fields were left out.
    /// </summary>
    public static (JsonElement Body, int Retired) WithoutRetiredFields(string key, JsonElement body)
    {
        if (!Fields.Value.TryGetValue(key, out var doc) || body.ValueKind != JsonValueKind.Object
            || !body.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object)
            return (body, 0);
        var kept = new JsonObject();
        var retired = 0;
        foreach (var p in fields.EnumerateObject())
        {
            if (doc.Fields.ContainsKey(p.Name)) kept[p.Name] = JsonNode.Parse(p.Value.GetRawText());
            else retired++;
        }
        if (retired == 0) return (body, 0);
        var copy = JsonNode.Parse(body.GetRawText())!.AsObject();
        copy["fields"] = kept;
        return (JsonDocument.Parse(copy.ToJsonString()).RootElement.Clone(), retired);
    }

    public static ValidationOutcome Validate(string key, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) return ValidationOutcome.Fail("The content isn't in the expected shape.");
        var raw = body.GetRawText();
        if (raw.Length > ContentLimits.MaxBodyBytes) return ValidationOutcome.Fail("This is too much content to save at once.");
        if (key == Announcements) return ValidateAnnouncements(body);
        if (key == Services) return ValidateServices(body);
        if (key == Gallery) return ValidateGallery(body);
        if (key == Testimonials) return ValidateTestimonials(body);
        if (!Fields.Value.TryGetValue(key, out var doc)) return ValidationOutcome.Fail("Unknown part of the website.");

        if (body.EnumerateObject().Any(p => p.Name != "fields") || !body.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object)
            return ValidationOutcome.Fail("The content isn't in the expected shape.");
        var canonical = new JsonObject();
        foreach (var p in fields.EnumerateObject())
        {
            if (!doc.Fields.TryGetValue(p.Name, out var def)) return ValidationOutcome.Fail("A field isn't one that can be edited.");
            if (p.Value.ValueKind != JsonValueKind.String) return ValidationOutcome.Fail($"{def.Label}: must be text.");
            var value = p.Value.GetString()!.Replace("\r\n", "\n");
            if (def.Type != "multiline" && def.Type != "rich") value = value.Trim();
            var error = CheckField(def, value);
            if (error is not null) return ValidationOutcome.Fail($"{def.Label}: {error}");
            canonical[p.Name] = value;
        }
        return new ValidationOutcome(true, null, new JsonObject { ["fields"] = canonical }.ToJsonString());
    }

    internal static string? CheckField(FieldDef def, string value)
    {
        if (value.Length > def.Max) return $"keep it to {def.Max} characters.";
        if (value.Any(c => char.IsControl(c) && c != '\n')) return "contains characters that can't be used.";
        var singleLine = def.Type is not ("multiline" or "rich");
        if (singleLine && value.Contains('\n')) return "must be on one line.";
        switch (def.Type)
        {
            case "text" or "multiline":
                return null;
            case "heading":
                return value.Count(c => c == '*') is 0 or 2 ? null : "use one pair of * around the pink words, or none.";
            case "rich":
                foreach (Match m in LinkPattern().Matches(value))
                    if (!SafeLinkTarget(m.Groups[2].Value)) return "links can only go to your own pages, a phone number or an email address.";
                return null;
            case "email":
                return value.Length == 0 || (MailAddress.TryCreate(value, out var a) && a.Address == value) ? null : "isn't a valid email address.";
            case "phone":
                var digits = value.Count(char.IsDigit);
                if (value.Length == 0) return def.Path == "business.phone.display" ? "can't be empty." : null;
                return digits is >= 10 and <= 15 && PhonePattern().IsMatch(value) ? null : "isn't a valid phone number.";
            case "url":
                return value.Length == 0 || (Uri.TryCreate(value, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(u.UserInfo))
                    ? null : "must be a web address starting with https://.";
            case "select":
                return def.Options.Contains(value) ? null : "choose one of the options.";
            default:
                return "can't be edited here.";
        }
    }

    /// <summary>Internal page paths, tel: and mailto: only. Never javascript:, data: or other sites.</summary>
    public static bool SafeLinkTarget(string target) =>
        InternalPath().IsMatch(target) || TelLink().IsMatch(target)
        || (target.StartsWith("mailto:", StringComparison.Ordinal) && MailAddress.TryCreate(target[7..], out var m) && m.Address == target[7..]);

    private static ValidationOutcome ValidateAnnouncements(JsonElement body)
    {
        if (body.EnumerateObject().Any(p => p.Name != "items") || !body.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return ValidationOutcome.Fail("The announcements aren't in the expected shape.");
        if (items.GetArrayLength() > 20) return ValidationOutcome.Fail("Keep to 20 announcements or fewer.");
        var list = new JsonArray();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Any(p => p.Name is not ("id" or "message" or "link" or "startsAt" or "endsAt")))
                return ValidationOutcome.Fail("An announcement isn't in the expected shape.");
            string Str(string name) => item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
            var message = Str("message");
            if (message.Length is 0 or > 120 || message.Any(char.IsControl)) return ValidationOutcome.Fail("Each announcement needs a message of up to 120 characters on one line.");
            var link = Str("link");
            if (link is not ("quote" or "services" or "none")) return ValidationOutcome.Fail("Choose where the announcement links to.");
            if (!Guid.TryParse(Str("id"), out var id)) return ValidationOutcome.Fail("An announcement is missing its id.");
            if (!DateTimeOffset.TryParse(Str("startsAt"), out var start) || !DateTimeOffset.TryParse(Str("endsAt"), out var end))
                return ValidationOutcome.Fail("Each announcement needs a start and an end date.");
            if (end <= start) return ValidationOutcome.Fail("An announcement must end after it starts.");
            if (end - start > TimeSpan.FromDays(366)) return ValidationOutcome.Fail("An announcement can run for a year at most.");
            list.Add(new JsonObject
            {
                ["id"] = id.ToString(),
                ["message"] = message,
                ["link"] = link,
                ["startsAt"] = start.ToUniversalTime().ToString("O"),
                ["endsAt"] = end.ToUniversalTime().ToString("O"),
            });
        }
        return new ValidationOutcome(true, null, new JsonObject { ["items"] = list }.ToJsonString());
    }

    private static readonly Lazy<string[]> Categories = new(() =>
    {
        using var stream = typeof(ContentSchema).Assembly.GetManifestResourceStream("editable.json")!;
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("galleryCategories").EnumerateArray().Select(e => e.GetString()!).ToArray();
    });

    public static IReadOnlyList<string> GalleryCategories => Categories.Value;

    /// <summary>
    /// Before-and-after pairs from the media library. Photo ids are checked against the library
    /// by <see cref="ContentReferences"/>; here only the shape and wording.
    /// </summary>
    private static ValidationOutcome ValidateGallery(JsonElement body)
    {
        if (body.EnumerateObject().Any(p => p.Name != "items") || !body.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return ValidationOutcome.Fail("The gallery isn't in the expected shape.");
        if (items.GetArrayLength() > 40) return ValidationOutcome.Fail("Keep to 40 photo pairs or fewer.");
        var list = new JsonArray();
        var ids = new HashSet<Guid>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Any(p => p.Name is not ("id" or "category" or "before" or "after" or "caption")))
                return ValidationOutcome.Fail("A photo pair isn't in the expected shape.");
            string Str(string name) => item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
            if (!Guid.TryParse(Str("id"), out var id) || !ids.Add(id)) return ValidationOutcome.Fail("A photo pair is missing its id.");
            if (!Guid.TryParse(Str("before"), out var before) || !Guid.TryParse(Str("after"), out var after))
                return ValidationOutcome.Fail("Each pair needs a before photo and an after photo.");
            if (before == after) return ValidationOutcome.Fail("Choose two different photos for before and after.");
            var category = Str("category");
            if (!GalleryCategories.Contains(category)) return ValidationOutcome.Fail("Choose a room for each photo pair.");
            var caption = Str("caption");
            if (caption.Length > 80 || caption.Any(char.IsControl)) return ValidationOutcome.Fail("Keep each caption to 80 characters on one line.");
            list.Add(new JsonObject
            {
                ["id"] = id.ToString(),
                ["category"] = category,
                ["before"] = before.ToString(),
                ["after"] = after.ToString(),
                ["caption"] = caption,
            });
        }
        return new ValidationOutcome(true, null, new JsonObject { ["items"] = list }.ToJsonString());
    }

    /// <summary>Customer reviews, each with the customer's permission recorded.</summary>
    private static ValidationOutcome ValidateTestimonials(JsonElement body)
    {
        if (body.EnumerateObject().Any(p => p.Name != "items") || !body.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return ValidationOutcome.Fail("The reviews aren't in the expected shape.");
        if (items.GetArrayLength() > 30) return ValidationOutcome.Fail("Keep to 30 reviews or fewer.");
        var list = new JsonArray();
        var ids = new HashSet<Guid>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || item.EnumerateObject().Any(p => p.Name is not ("id" or "quote" or "firstName" or "neighborhood" or "date" or "permission")))
                return ValidationOutcome.Fail("A review isn't in the expected shape.");
            string Str(string name) => item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
            if (!Guid.TryParse(Str("id"), out var id) || !ids.Add(id)) return ValidationOutcome.Fail("A review is missing its id.");
            var quote = Str("quote").Replace("\r\n", "\n");
            if (quote.Length is 0 or > 400 || quote.Any(c => char.IsControl(c) && c != '\n')) return ValidationOutcome.Fail("Each review needs the customer's words, up to 400 characters.");
            var firstName = Str("firstName");
            if (firstName.Length is 0 or > 40 || firstName.Any(char.IsControl)) return ValidationOutcome.Fail("Each review needs the customer's first name (up to 40 characters).");
            var neighborhood = Str("neighborhood");
            var date = Str("date");
            if (neighborhood.Length > 60 || date.Length > 30 || neighborhood.Any(char.IsControl) || date.Any(char.IsControl))
                return ValidationOutcome.Fail("Keep the area to 60 characters and the date to 30.");
            var permission = item.TryGetProperty("permission", out var p) && p.ValueKind == JsonValueKind.True;
            list.Add(new JsonObject
            {
                ["id"] = id.ToString(),
                ["quote"] = quote,
                ["firstName"] = firstName,
                ["neighborhood"] = neighborhood,
                ["date"] = date,
                ["permission"] = permission,
            });
        }
        return new ValidationOutcome(true, null, new JsonObject { ["items"] = list }.ToJsonString());
    }

    public static readonly string[] ServiceIcons = ["home", "bucket", "key", "repeat", "gem"];
    public static readonly string[] ServiceGrounds = ["white", "blush", "ink", "pink"];
    private static readonly string[] ServiceProps =
        ["key", "name", "offered", "summary", "tagline", "description", "goodFor", "quoteHint", "icon", "ground", "inclusions", "pricing"];

    /// <summary>
    /// The services list: order, wording and whether each is offered. Keys are stable ids that
    /// quote requests keep, so renaming a service never rewrites history. Plain text only.
    /// </summary>
    private static ValidationOutcome ValidateServices(JsonElement body)
    {
        if (body.EnumerateObject().Any(p => p.Name != "items") || !body.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return ValidationOutcome.Fail("The services aren't in the expected shape.");
        if (items.GetArrayLength() is 0 or > 12) return ValidationOutcome.Fail("List between 1 and 12 services.");
        var list = new JsonArray();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var anyOffered = false;
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Any(p => !ServiceProps.Contains(p.Name)))
                return ValidationOutcome.Fail("A service isn't in the expected shape.");
            string? error = null;
            string Text(string prop, string label, int min, int max)
            {
                var v = item.TryGetProperty(prop, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()!.Trim() : "";
                if (error is null && (v.Length < min || v.Length > max || v.Any(char.IsControl)))
                    error = min > 0 ? $"{label}: write 1 to {max} characters on one line." : $"{label}: keep it to {max} characters on one line.";
                return v;
            }
            JsonArray? List(string prop, string label, int maxItems, int maxLength)
            {
                if (!item.TryGetProperty(prop, out var e) || e.ValueKind == JsonValueKind.Null) return [];
                if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() > maxItems || e.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String))
                {
                    error ??= $"{label}: up to {maxItems} short lines.";
                    return null;
                }
                var arr = new JsonArray();
                foreach (var x in e.EnumerateArray())
                {
                    var v = x.GetString()!.Trim();
                    if (v.Length == 0) continue;
                    if (v.Length > maxLength || v.Any(char.IsControl)) { error ??= $"{label}: keep each line to {maxLength} characters."; return null; }
                    arr.Add(v);
                }
                return arr;
            }

            var key = Text("key", "Service id", 2, 40);
            var name = Text("name", "Service name", 1, 40);
            var summary = Text("summary", "Short description", 1, 140);
            var tagline = Text("tagline", "Tagline", 0, 60);
            var description = Text("description", "Description", 0, 400);
            var quoteHint = Text("quoteHint", "Contact form hint", 1, 40);
            var icon = Text("icon", "Icon", 1, 20);
            var ground = Text("ground", "Colour", 1, 20);
            var pricing = Text("pricing", "Pricing", 0, 120);
            var goodFor = List("goodFor", "Good for", 4, 30);
            var inclusions = List("inclusions", "What's included", 12, 100);
            if (error is not null) return ValidationOutcome.Fail(error);
            if (!ServiceKey().IsMatch(key) || key == Quotes.InquiryDto.NotSureKey) return ValidationOutcome.Fail("A service id isn't valid.");
            if (!keys.Add(key)) return ValidationOutcome.Fail("Two services have the same id.");
            if (!names.Add(name)) return ValidationOutcome.Fail($"Two services are called \"{name}\". Give each a different name.");
            if (!ServiceIcons.Contains(icon)) return ValidationOutcome.Fail($"{name}: choose one of the icons.");
            if (!ServiceGrounds.Contains(ground)) return ValidationOutcome.Fail($"{name}: choose one of the colours.");
            if (!item.TryGetProperty("offered", out var offeredEl) || offeredEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return ValidationOutcome.Fail($"{name}: say whether it's offered.");
            var offered = offeredEl.GetBoolean();
            anyOffered |= offered;
            list.Add(new JsonObject
            {
                ["key"] = key,
                ["name"] = name,
                ["offered"] = offered,
                ["summary"] = summary,
                ["tagline"] = tagline,
                ["description"] = description,
                ["goodFor"] = goodFor,
                ["quoteHint"] = quoteHint,
                ["icon"] = icon,
                ["ground"] = ground,
                ["inclusions"] = inclusions,
                ["pricing"] = pricing,
            });
        }
        if (!anyOffered) return ValidationOutcome.Fail("Offer at least one service, or customers can't ask for a quote.");
        return new ValidationOutcome(true, null, new JsonObject { ["items"] = list }.ToJsonString());
    }

    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex ServiceKey();

    [GeneratedRegex(@"\[([^\]\n]{1,120})\]\(([^)\s]{1,300})\)")]
    private static partial Regex LinkPattern();
    [GeneratedRegex(@"^/(?!/)[A-Za-z0-9/_\-#]*$")]
    private static partial Regex InternalPath();
    [GeneratedRegex(@"^tel:\+?[0-9]{7,15}$")]
    private static partial Regex TelLink();
    [GeneratedRegex(@"^[0-9+()\-. ]+$")]
    private static partial Regex PhonePattern();
}
