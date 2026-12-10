using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MopBoss.Server.Data;

namespace MopBoss.Server.Quotes;

/// <summary>
/// The JSON body the website's contact form sends. Mirrors InquiryPayload in
/// mopboss.client/src/lib/contact/submit.ts. Unknown properties are rejected, so a body from
/// the retired quote form is refused rather than half-read.
/// </summary>
public partial class InquiryDto : IValidatableObject
{
    /// <summary>Reserved service key for "Other / Not sure". Never a published service's key.</summary>
    public const string NotSureKey = "not-sure";
    public const string NotSureName = "Other / Not sure";

    [StringLength(QuoteLimits.Name)] public string Name { get; set; } = "";
    [StringLength(QuoteLimits.Email)] public string? Email { get; set; }
    [StringLength(QuoteLimits.Phone)] public string? Phone { get; set; }

    /// <summary>Call, Text or Email. Decides which of phone or email is required.</summary>
    [StringLength(QuoteLimits.ContactMethod)] public string PreferredContact { get; set; } = "";

    /// <summary>City or ZIP code.</summary>
    [StringLength(QuoteLimits.Location)] public string Location { get; set; } = "";

    /// <summary>The service's stable id, or <see cref="NotSureKey"/>. Checked against what's offered now.</summary>
    [StringLength(QuoteLimits.ServiceKey)] public string ServiceKey { get; set; } = "";

    /// <summary>The service's name as the visitor saw it (the stored name comes from the server).</summary>
    [StringLength(QuoteLimits.Choice)] public string? Service { get; set; }

    /// <summary>How often, for one-time or recurring residential cleaning. Optional; one of <see cref="Frequencies"/>.</summary>
    [StringLength(QuoteLimits.Choice)] public string? Frequency { get; set; }

    /// <summary>The answers to "How often?". Same list as the client (FREQUENCIES in form.ts).</summary>
    public static readonly string[] Frequencies = ["One-time", "Weekly", "Every two weeks", "Monthly", "Not sure yet"];

    [StringLength(QuoteLimits.Notes)] public string Message { get; set; } = "";

    /// <summary>Honeypot. People never see this field; anything in it means a bot.</summary>
    [StringLength(200)] public string? Website { get; set; }

    /// <summary>Client clock, informational only. The server records its own time.</summary>
    public DateTimeOffset? SubmittedAt { get; set; }

    public bool IsLikelyBot => !string.IsNullOrWhiteSpace(Website);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Name))
            yield return new ValidationResult("A name is required.", ["name"]);
        if (!ContactMethods.All.Contains(PreferredContact))
            yield return new ValidationResult("Choose call, text or email.", ["preferredContact"]);

        var wantsPhone = PreferredContact is ContactMethods.Call or ContactMethods.Text;
        if (wantsPhone && string.IsNullOrWhiteSpace(Phone))
            yield return new ValidationResult("A phone number is needed to call or text you.", ["phone"]);
        if (PreferredContact == ContactMethods.Email && string.IsNullOrWhiteSpace(Email))
            yield return new ValidationResult("An email address is needed to email you.", ["email"]);
        if (!string.IsNullOrWhiteSpace(Email) && !EmailPattern().IsMatch(Email.Trim()))
            yield return new ValidationResult("The email address looks incomplete.", ["email"]);
        if (!string.IsNullOrWhiteSpace(Phone) && Phone.Count(char.IsDigit) is < 10 or > 15)
            yield return new ValidationResult("The phone number needs 10 digits.", ["phone"]);

        if (Location.Trim().Length < 2 || !Location.Any(char.IsLetterOrDigit))
            yield return new ValidationResult("Add your city or ZIP code.", ["location"]);
        if (string.IsNullOrWhiteSpace(ServiceKey))
            yield return new ValidationResult("Choose a service, or Other / Not sure.", ["serviceKey"]);
        if (!string.IsNullOrWhiteSpace(Frequency) && !Frequencies.Contains(Frequency.Trim()))
            yield return new ValidationResult("Choose how often from the list.", ["frequency"]);
        if (string.IsNullOrWhiteSpace(Message))
            yield return new ValidationResult("Tell Linda a little about what you need.", ["message"]);

        if (HasControlCharacters(Name) || HasControlCharacters(Phone) || HasControlCharacters(Email)
            || HasControlCharacters(Location) || HasControlCharacters(Service))
            yield return new ValidationResult("Contact details cannot contain line breaks or control characters.", ["name"]);
        if (Message.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            yield return new ValidationResult("The message contains characters that can't be used.", ["message"]);
    }

    /// <summary>
    /// SHA-256 over the normalised inquiry (honeypot, display name and client clock excluded).
    /// Equal hashes mean "the same inquiry", used for idempotent replays and resubmit detection.
    /// </summary>
    public string ComputeHash()
    {
        static string N(string? v) => (v ?? "").Trim().ToUpperInvariant();
        var canonical = string.Join('\u001f',
            "inquiry", "key:" + ServiceKey.Trim(), N(Name), new string((Phone ?? "").Where(char.IsDigit).ToArray()),
            N(Email), N(PreferredContact), N(Location), Message.Trim());
        // Added only when answered, so inquiries without it hash exactly as before.
        if (!string.IsNullOrWhiteSpace(Frequency))
            canonical += "\u001ffrequency:" + N(Frequency);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static bool HasControlCharacters(string? value) => value is not null && value.Any(char.IsControl);

    // Same rule as the client (src/lib/contact/form.ts).
    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$")]
    private static partial Regex EmailPattern();
}
