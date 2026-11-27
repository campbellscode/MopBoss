namespace MopBoss.Server.Admin;

public class AdminOptions
{
    public const string Section = "Admin";

    /// <summary>
    /// Where the Command Center is opened, e.g. https://www.example.com. Used only to build
    /// links in account emails (setup, password reset). Must be https in Production.
    /// </summary>
    public string? PublicOrigin { get; set; }

    /// <summary>Signed out after this long without activity.</summary>
    public int IdleTimeoutMinutes { get; set; } = 60;

    /// <summary>Signed out after this long regardless of activity.</summary>
    public int AbsoluteLifetimeHours { get; set; } = 12;

    /// <summary>How long setup and password-reset links work.</summary>
    public int LinkLifetimeMinutes { get; set; } = 30;
}

/// <summary>ASP.NET Core Data Protection key protection (keys themselves live in SQL Server).</summary>
public class KeyProtectionOptions
{
    public const string Section = "DataProtection";

    /// <summary>PFX certificate used to encrypt the key ring at rest. Required in Production.</summary>
    public string? CertificatePath { get; set; }
    public string? CertificatePassword { get; set; }
}
