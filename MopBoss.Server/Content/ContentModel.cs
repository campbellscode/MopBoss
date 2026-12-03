namespace MopBoss.Server.Content;

public enum RevisionState
{
    Draft,
    Published,
    Superseded,
    Discarded,
}

/// <summary>
/// One version of one area of website content (for example "home" or "business"). Each area
/// has at most one Draft and at most one Published revision (unique filtered indexes);
/// publishing supersedes the previous one, so every published version stays recoverable.
/// Bodies are schema-validated JSON (no HTML, no script, no styles).
/// </summary>
public class ContentRevision
{
    public long Id { get; set; }
    public required string DocumentKey { get; set; }
    public int Version { get; set; }
    public RevisionState State { get; set; }
    public required string BodyJson { get; set; }
    /// <summary>The published version this draft started from (null if none existed).</summary>
    public int? BasedOnVersion { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public Guid? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public Guid? PublishedBy { get; set; }
    public DateTimeOffset? PublishedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public static class ContentLimits
{
    public const int Key = 40;
    /// <summary>Largest stored document. Page copy is a few KB.</summary>
    public const int MaxBodyBytes = 64 * 1024;
}
