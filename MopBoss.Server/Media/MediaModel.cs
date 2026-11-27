using System.Security.Cryptography;

namespace MopBoss.Server.Media;

/// <summary>
/// One photo in the media library. Only re-encoded variants are kept (never the uploaded
/// file), so camera metadata and GPS positions are gone before anything is stored.
/// <see cref="PublicId"/> is random and changes when the photo is replaced, so a published
/// address never shows a different picture and cached copies never go stale.
/// </summary>
public class MediaAsset
{
    public Guid Id { get; set; }

    /// <summary>Unguessable id used in public addresses (/media/{PublicId}/{width}.webp).</summary>
    public required string PublicId { get; set; }

    /// <summary>The uploaded file's name, cleaned, for Linda's reference only.</summary>
    public required string FileName { get; set; }

    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>Total bytes of the stored variants.</summary>
    public long Bytes { get; set; }

    /// <summary>Variant widths stored, comma-separated (for example "480,960,1600").</summary>
    public required string Variants { get; set; }

    /// <summary>Describes the photo for people using screen readers (required before publishing).</summary>
    public string AltText { get; set; } = "";

    /// <summary>Linda confirmed she has the customer's permission to show this photo.</summary>
    public bool PermissionConfirmed { get; set; }
    public Guid? PermissionConfirmedBy { get; set; }
    public DateTimeOffset? PermissionConfirmedAtUtc { get; set; }

    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public Guid? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>Archived photos are hidden from the library and can't be published.</summary>
    public DateTimeOffset? ArchivedAtUtc { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public IReadOnlyList<int> VariantWidths =>
        Variants.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();

    /// <summary>22 url-safe characters from 16 random bytes.</summary>
    public static string NewPublicId() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public static class MediaLimits
{
    public const int PublicId = 22;
    public const int FileName = 120;
    public const int AltText = 200;
    public const int Variants = 40;

    /// <summary>Widths stored for every photo (smaller photos keep their own width as the largest).</summary>
    public static readonly int[] Widths = [480, 960, 1600];
}
