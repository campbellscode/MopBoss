using ImageMagick;
using ImageMagick.Configuration;
using Microsoft.Extensions.Options;

namespace MopBoss.Server.Media;

/// <summary>An upload we won't store, with a message Linda can act on.</summary>
public sealed class MediaRejectedException(string message) : Exception(message);

public sealed record ProcessedImage(int Width, int Height, IReadOnlyList<(int Width, byte[] Webp)> Variants);

public enum ImageKind
{
    Jpeg,
    Png,
    Webp,
    Heic,
}

/// <summary>
/// Turns an uploaded photo into clean WebP variants. Defences, in order:
/// 1. The file must start like a JPEG, PNG, WebP or HEIC/HEIF photo (checked here, not by
///    ImageMagick), and is decoded only with that one coder.
/// 2. ImageMagick's policy allows reading only those formats and writing only WebP; every
///    delegate (external program), script-like format and file-path indirection is off.
/// 3. Size is checked from the header (ping) before any pixels are decoded; memory, area,
///    dimensions, frames and time are capped; nothing spills to disk.
/// 4. One photo is processed at a time, so uploads can't exhaust the server.
/// 5. The output is re-encoded from pixels: metadata (EXIF, GPS, camera details, comments)
///    is not carried over, and the orientation is applied first.
/// </summary>
public sealed class ImageProcessor
{
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private static readonly Lock InitLock = new();
    private static bool _initialized;

    private readonly MediaOptions _options;

    public const string Policy = """
        <policymap>
          <policy domain="delegate" rights="none" pattern="*" />
          <policy domain="path" rights="none" pattern="@*" />
          <policy domain="module" rights="none" pattern="{MSL,MVG,PS,PDF,EPS,XPS,SVG,TEXT,URL,HTTP,HTTPS,FTP,EPHEMERAL,MAGICK,LABEL,CAPTION}" />
          <policy domain="coder" rights="none" pattern="*" />
          <policy domain="coder" rights="read" pattern="{JPEG,PNG,HEIC}" />
          <policy domain="coder" rights="read | write" pattern="{WEBP}" />
          <policy domain="resource" name="disk" value="0" />
          <policy domain="resource" name="list-length" value="8" />
        </policymap>
        """;

    public ImageProcessor(IOptions<MediaOptions> options)
    {
        _options = options.Value;
        lock (InitLock)
        {
            if (_initialized) return;
            var files = ConfigurationFiles.Default;
            files.Policy.Data = Policy;
            MagickNET.Initialize(files);
            ResourceLimits.Memory = (ulong)_options.MaxMemoryBytes;
            ResourceLimits.Area = (ulong)_options.MaxPixels * 2;
            ResourceLimits.Width = (uint)_options.MaxDimension;
            ResourceLimits.Height = (uint)_options.MaxDimension;
            ResourceLimits.Time = (ulong)_options.MaxSeconds;
            ResourceLimits.Disk = 0;
            _initialized = true;
        }
    }

    /// <summary>What the file really is, from its first bytes (null if it isn't a supported photo).</summary>
    public static ImageKind? Sniff(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return ImageKind.Jpeg;
        if (head.Length >= 8 && head[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ImageKind.Png;
        if (head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8)) return ImageKind.Webp;
        if (head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8))
        {
            var brand = System.Text.Encoding.ASCII.GetString(head[8..12]);
            if (brand is "heic" or "heix" or "heim" or "heis" or "hevc" or "hevx" or "mif1" or "msf1") return ImageKind.Heic;
        }
        return null;
    }

    private static MagickFormat FormatOf(ImageKind kind) => kind switch
    {
        ImageKind.Jpeg => MagickFormat.Jpeg,
        ImageKind.Png => MagickFormat.Png,
        ImageKind.Webp => MagickFormat.WebP,
        _ => MagickFormat.Heic,
    };

    public const string TooManyPixels = "That photo has too many pixels. Please use a normal camera or phone photo.";

    public const string NotAPhoto = "This isn't a photo we can use. Please choose a JPEG, PNG, WebP or iPhone (HEIC) photo.";

    public async Task<ProcessedImage> ProcessAsync(byte[] data, CancellationToken cancellationToken)
    {
        if (data.Length == 0) throw new MediaRejectedException("That file is empty.");
        if (data.Length > _options.MaxUploadBytes)
            throw new MediaRejectedException($"That photo is too large. Please use one under {_options.MaxUploadBytes / (1024 * 1024)} MB.");
        var kind = Sniff(data) ?? throw new MediaRejectedException(NotAPhoto);

        await OneAtATime.WaitAsync(cancellationToken);
        try
        {
            return await Task.Run(() => Process(data, kind), cancellationToken);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private ProcessedImage Process(byte[] data, ImageKind kind)
    {
        var settings = new MagickReadSettings { Format = FormatOf(kind), FrameIndex = 0, FrameCount = 1 };
        try
        {
            // Dimensions from the header only, before decoding any pixels (decompression bombs).
            var info = new MagickImageInfo();
            info.Read(data, settings);
            if (info.Width == 0 || info.Height == 0) throw new MediaRejectedException(NotAPhoto);
            if (info.Width > _options.MaxDimension || info.Height > _options.MaxDimension
                || (long)info.Width * info.Height > _options.MaxPixels)
                throw new MediaRejectedException(TooManyPixels);

            using var image = new MagickImage();
            var damaged = false;
            image.Warning += (_, e) => damaged |= e.Exception is MagickCorruptImageWarningException;
            image.Read(data, settings);
            if (damaged) throw new MediaRejectedException(NotAPhoto); // e.g. a truncated upload
            image.AutoOrient();
            var profile = image.GetColorProfile();
            if (profile is not null && image.ColorSpace != ColorSpace.sRGB) image.TransformColorSpace(profile, ColorProfiles.SRGB);
            image.Strip();

            var widths = MediaLimits.Widths.Where(w => w < image.Width).ToList();
            widths.Add(Math.Min((int)image.Width, MediaLimits.Widths[^1]));
            var variants = new List<(int, byte[])>();
            foreach (var width in widths.Distinct().Order())
            {
                using var copy = image.Clone();
                if (copy.Width != width) copy.Resize((uint)width, 0);
                copy.Strip();
                copy.Quality = 82;
                copy.Format = MagickFormat.WebP;
                variants.Add((width, copy.ToByteArray()));
            }
            return new ProcessedImage((int)image.Width, (int)image.Height, variants);
        }
        catch (MagickResourceLimitErrorException)
        {
            throw new MediaRejectedException(TooManyPixels);
        }
        catch (MagickException)
        {
            // Corrupt, truncated, disguised or over a limit: never store it, never echo details.
            throw new MediaRejectedException(NotAPhoto);
        }
    }
}
