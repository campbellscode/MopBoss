using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace MopBoss.Server.Media;

public interface IMediaStorage
{
    Task SaveAsync(string publicId, IReadOnlyList<(int Width, byte[] Webp)> variants, CancellationToken ct);
    Stream? OpenRead(string publicId, int width);
    void Delete(string publicId);
    string Root { get; }
}

/// <summary>
/// Photos on disk under Media:Root, outside the application folder:
/// {Root}/{first two characters}/{PublicId}/{width}.webp. Paths are built only from a
/// validated PublicId and an integer width, never from anything a person typed, so there is
/// no way to reach outside the folder. Files are written to a temporary name and renamed.
/// </summary>
public sealed partial class FileSystemMediaStorage : IMediaStorage
{
    public string Root { get; }

    public FileSystemMediaStorage(IOptions<MediaOptions> options, IHostEnvironment environment)
    {
        Root = options.Value.ResolveRoot(environment.EnvironmentName);
        Directory.CreateDirectory(Root);
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{22}$")]
    private static partial Regex PublicIdPattern();

    public static bool IsPublicId(string? value) => value is not null && PublicIdPattern().IsMatch(value);

    private string Folder(string publicId)
    {
        if (!IsPublicId(publicId)) throw new ArgumentException("Not a media id.", nameof(publicId));
        var folder = Path.GetFullPath(Path.Combine(Root, publicId[..2], publicId));
        if (!folder.StartsWith(Path.GetFullPath(Root) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Media path escaped its folder.");
        return folder;
    }

    public async Task SaveAsync(string publicId, IReadOnlyList<(int Width, byte[] Webp)> variants, CancellationToken ct)
    {
        var folder = Folder(publicId);
        Directory.CreateDirectory(folder);
        foreach (var (width, bytes) in variants)
        {
            var final = Path.Combine(folder, $"{width}.webp");
            var temp = final + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllBytesAsync(temp, bytes, ct);
            File.Move(temp, final, overwrite: true);
        }
    }

    public Stream? OpenRead(string publicId, int width)
    {
        if (!IsPublicId(publicId) || width is <= 0 or > 10_000) return null;
        var path = Path.Combine(Folder(publicId), $"{width}.webp");
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true) : null;
    }

    public void Delete(string publicId)
    {
        var folder = Folder(publicId);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}
