namespace MopBoss.Server.Media;

/// <summary>Configuration section "Media".</summary>
public sealed class MediaOptions
{
    public const string Section = "Media";

    /// <summary>
    /// Folder for stored photos. Must be outside the application and deployment folders so a
    /// redeploy never deletes photos. Required in Production; Development defaults to
    /// "%LOCALAPPDATA%/MopBoss/media-dev".
    /// </summary>
    public string? Root { get; set; }

    /// <summary>Largest accepted upload. Phone photos are usually 2-8 MB.</summary>
    public long MaxUploadBytes { get; set; } = 25 * 1024 * 1024;

    /// <summary>Largest accepted image, in pixels (width x height). 50 MP covers current phones.</summary>
    public long MaxPixels { get; set; } = 50_000_000;

    /// <summary>Longest accepted side, in pixels.</summary>
    public int MaxDimension { get; set; } = 12_000;

    /// <summary>Memory ImageMagick may use for one photo before it gives up.</summary>
    public long MaxMemoryBytes { get; set; } = 512L * 1024 * 1024;

    /// <summary>Seconds one photo may take to process.</summary>
    public int MaxSeconds { get; set; } = 60;

    public string ResolveRoot(string environmentName) =>
        !string.IsNullOrWhiteSpace(Root)
            ? Path.GetFullPath(Root)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MopBoss",
                environmentName == "Development" ? "media-dev" : "media-" + environmentName.ToLowerInvariant());
}
