using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MopBoss.Server.Data;

namespace MopBoss.Server.Applications;

/// <summary>
/// The JSON body of the website's job application form. Mirrors ApplicationPayload in
/// mopboss.client/src/lib/careers/form.ts; unknown properties are rejected.
/// </summary>
public partial class ApplicationDto : IValidatableObject
{
    public static readonly string[] Availabilities = ["Full-time", "Part-time", "Either"];
    public static readonly string[] ExperienceLevels = ["None yet", "Less than 1 year", "1 to 3 years", "More than 3 years"];

    [StringLength(QuoteLimits.Name)] public string Name { get; set; } = "";
    [StringLength(QuoteLimits.Phone)] public string Phone { get; set; } = "";
    [StringLength(QuoteLimits.Email)] public string? Email { get; set; }
    [StringLength(QuoteLimits.ContactMethod)] public string PreferredContact { get; set; } = "";
    [StringLength(QuoteLimits.Location)] public string Location { get; set; } = "";
    [StringLength(QuoteLimits.Choice)] public string Availability { get; set; } = "";
    [StringLength(QuoteLimits.Choice)] public string Experience { get; set; } = "";
    /// <summary>Required: null means not answered.</summary>
    public bool? HasTransportation { get; set; }
    [StringLength(ApplicationLimits.About)] public string About { get; set; } = "";

    /// <summary>Honeypot. People never see this field; anything in it means a bot.</summary>
    [StringLength(200)] public string? Website { get; set; }

    /// <summary>Client clock, informational only.</summary>
    public DateTimeOffset? SubmittedAt { get; set; }

    public bool IsLikelyBot => !string.IsNullOrWhiteSpace(Website);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Name))
            yield return new ValidationResult("A name is required.", ["name"]);
        if (Phone.Count(char.IsDigit) is < 10 or > 15)
            yield return new ValidationResult("A phone number with 10 digits is required.", ["phone"]);
        if (!ContactMethods.All.Contains(PreferredContact))
            yield return new ValidationResult("Choose call, text or email.", ["preferredContact"]);
        if (PreferredContact == ContactMethods.Email && string.IsNullOrWhiteSpace(Email))
            yield return new ValidationResult("An email address is needed to email you.", ["email"]);
        if (!string.IsNullOrWhiteSpace(Email) && !EmailPattern().IsMatch(Email.Trim()))
            yield return new ValidationResult("The email address looks incomplete.", ["email"]);
        if (Location.Trim().Length < 2 || !Location.Any(char.IsLetterOrDigit))
            yield return new ValidationResult("Add your city or ZIP code.", ["location"]);
        if (!Availabilities.Contains(Availability))
            yield return new ValidationResult("Choose full-time, part-time or either.", ["availability"]);
        if (!ExperienceLevels.Contains(Experience))
            yield return new ValidationResult("Choose how much cleaning experience you have.", ["experience"]);
        if (HasTransportation is null)
            yield return new ValidationResult("Say whether you have reliable transportation.", ["hasTransportation"]);
        if (string.IsNullOrWhiteSpace(About))
            yield return new ValidationResult("Tell Linda a little about yourself.", ["about"]);

        if (HasControlCharacters(Name) || HasControlCharacters(Phone) || HasControlCharacters(Email) || HasControlCharacters(Location))
            yield return new ValidationResult("Contact details cannot contain line breaks or control characters.", ["name"]);
        if (About.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            yield return new ValidationResult("The message contains characters that can't be used.", ["about"]);
    }

    /// <summary>SHA-256 over the normalised application (honeypot and client clock excluded).</summary>
    public string ComputeHash()
    {
        static string N(string? v) => (v ?? "").Trim().ToUpperInvariant();
        var canonical = string.Join('\u001f',
            "application", N(Name), new string(Phone.Where(char.IsDigit).ToArray()), N(Email), N(PreferredContact),
            N(Location), N(Availability), N(Experience), HasTransportation == true ? "Y" : "N", About.Trim());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static bool HasControlCharacters(string? value) => value is not null && value.Any(char.IsControl);

    // Same rule as the contact form (InquiryDto) and the client.
    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$")]
    private static partial Regex EmailPattern();
}

public static class ApplicationLimits
{
    public const int About = 2000;
}
