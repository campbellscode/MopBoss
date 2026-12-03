using System.Net;
using Microsoft.Data.SqlClient;

namespace MopBoss.Server.Configuration;

/// <summary>
/// Refuses to start with configuration that could touch the wrong database, email
/// the wrong people, or run without encryption in production. Messages never include
/// connection strings, passwords or addresses.
/// </summary>
public static class StartupValidation
{
    public const string DevelopmentDatabase = "MB-Dev";
    public const string ProductionDatabase = "MB-Prod";
    public const string ConnectionStringName = "MopBoss";

    /// <summary>
    /// The development site hosted on the internet (dev.mopboss513.com). It uses MB-Dev like
    /// local Development, but gets Production's hardening: no developer pages, https-only
    /// origins, secure cookies, an encrypted key ring, encrypted database connections,
    /// persistent photos, and email that can only ever reach a test inbox.
    /// </summary>
    public const string HostedDevelopment = "HostedDevelopment";

    public record DatabaseTarget(string Environment, string Database);

    /// <summary>The only database each environment may use. Other environments may use neither.</summary>
    public static string? ExpectedDatabase(string environment) => environment switch
    {
        "Development" or HostedDevelopment => DevelopmentDatabase,
        "Production" => ProductionDatabase,
        _ => null,
    };

    /// <summary>Environments reachable from the internet, which get the deployed-site rules.</summary>
    public static bool IsHosted(string environment) => environment is "Production" or HostedDevelopment;

    /// <param name="otherConnectionNames">
    /// Names (never values) of any other ConnectionStrings entries, used only to point out a
    /// likely misnamed key such as Visual Studio's default "DefaultConnection". They are never used.
    /// </param>
    public static (DatabaseTarget? Target, List<string> Errors) ValidateDatabase(
        string environment, string? connectionString, IEnumerable<string>? otherConnectionNames = null)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            var others = (otherConnectionNames ?? [])
                .Where(n => !string.Equals(n, ConnectionStringName, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(n => $"ConnectionStrings:{n}")
                .ToList();
            var hint = others.Count == 0
                ? ""
                : $" Found {string.Join(", ", others)} instead; this API reads only " +
                  $"ConnectionStrings:{ConnectionStringName}, so rename that key if it is the right one.";
            errors.Add(
                $"ConnectionStrings:{ConnectionStringName} is not set for the {environment} environment. " +
                "There is deliberately no fallback. Use user secrets in Development and an " +
                "environment variable or secret manager in Production." + hint);
            return (null, errors);
        }

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (Exception)
        {
            errors.Add($"ConnectionStrings:{ConnectionStringName} is not a valid SQL Server connection string.");
            return (null, errors);
        }

        var database = builder.InitialCatalog;
        if (string.IsNullOrWhiteSpace(database))
        {
            errors.Add($"ConnectionStrings:{ConnectionStringName} must name its database (Initial Catalog / Database).");
            return (null, errors);
        }

        var expected = ExpectedDatabase(environment);
        if (expected is not null && !string.Equals(database, expected, StringComparison.OrdinalIgnoreCase))
            errors.Add($"The {environment} environment must use {expected}, but the connection string targets '{database}'.");
        if (expected is null
            && (string.Equals(database, DevelopmentDatabase, StringComparison.OrdinalIgnoreCase)
                || string.Equals(database, ProductionDatabase, StringComparison.OrdinalIgnoreCase)))
            errors.Add($"The {environment} environment may not use {DevelopmentDatabase} or {ProductionDatabase}.");

        if (IsHosted(environment) && builder.Encrypt == SqlConnectionEncryptOption.Optional)
            errors.Add($"{environment} database connections must be encrypted (Encrypt=True or Strict).");
        // The hosted development site may trust the certificate of its SQL Server (often
        // self-signed). Production must validate it, unless SQL Server is on this same machine:
        // the connection stays encrypted and never crosses a network (see SqlLocality).
        if (environment == "Production" && builder.TrustServerCertificate && !SqlLocality.IsSameMachine(builder.DataSource))
            errors.Add("Production database connections must validate the server certificate (TrustServerCertificate=False) " +
                       "unless SQL Server is on this same machine.");

        return (errors.Count == 0 ? new DatabaseTarget(environment, database) : null, errors);
    }

    public static List<string> ValidateSmtp(string environment, SmtpOptions smtp)
    {
        var errors = new List<string>();
        var isProduction = environment == "Production";

        if (!smtp.IsConfigured)
        {
            if (isProduction)
                errors.Add("Production requires Smtp:Host, Smtp:From and Smtp:To so Linda is notified.");
            return errors; // Outside Production an unconfigured notifier only logs.
        }

        if (!TryAddress(smtp.From) || !TryAddress(smtp.To))
            errors.Add("Smtp:From and Smtp:To must be valid email addresses.");
        if (smtp.Port is <= 0 or > 65535)
            errors.Add("Smtp:Port must be between 1 and 65535.");
        if (smtp.TimeoutSeconds is < 5 or > 300)
            errors.Add("Smtp:TimeoutSeconds must be between 5 and 300.");

        // A test inbox must never be Linda's real address (or the sender).
        if (!string.IsNullOrWhiteSpace(smtp.DevelopmentRecipientOverride)
            && (SameAddress(smtp.DevelopmentRecipientOverride, smtp.To) || SameAddress(smtp.DevelopmentRecipientOverride, smtp.From)))
            errors.Add("Smtp:DevelopmentRecipientOverride must be a separate test inbox, not Smtp:To or Smtp:From.");

        if (isProduction)
        {
            if (smtp.Security == SmtpSecurity.None)
                errors.Add("Production SMTP must use StartTls or SslOnConnect.");
            if (!string.IsNullOrWhiteSpace(smtp.DevelopmentRecipientOverride))
                errors.Add("Smtp:DevelopmentRecipientOverride must be empty in Production.");
        }
        else if (environment == HostedDevelopment)
        {
            // The hosted development site is public: whatever the relay, every email goes
            // to the test inbox, so a real customer or Linda can never be emailed from it.
            if (string.IsNullOrWhiteSpace(smtp.DevelopmentRecipientOverride))
                errors.Add($"{HostedDevelopment} requires Smtp:DevelopmentRecipientOverride (a test inbox) whenever SMTP is configured.");
            else if (!TryAddress(smtp.DevelopmentRecipientOverride))
                errors.Add("Smtp:DevelopmentRecipientOverride must be a valid email address.");
            if (smtp.Security == SmtpSecurity.None && !IsLoopback(smtp.Host!))
                errors.Add($"{HostedDevelopment} SMTP must use StartTls or SslOnConnect unless the relay is on this machine.");
        }
        else if (!IsLoopback(smtp.Host!))
        {
            // A real relay outside Production must never reach Linda or customers.
            if (string.IsNullOrWhiteSpace(smtp.DevelopmentRecipientOverride))
                errors.Add(
                    $"In {environment}, a non-local SMTP host requires Smtp:DevelopmentRecipientOverride " +
                    "(a test inbox). Otherwise use a local capture service such as smtp4dev or Mailpit.");
            else if (!TryAddress(smtp.DevelopmentRecipientOverride))
                errors.Add("Smtp:DevelopmentRecipientOverride must be a valid email address.");
        }

        return errors;
    }

    public static List<string> ValidateNotifications(string environment, NotificationOptions n, SmtpOptions smtp)
    {
        var errors = new List<string>();
        // There is no separate worker process: switching it off in Production would leave
        // every request unemailed.
        if (environment == "Production" && !n.WorkerEnabled)
            errors.Add("Notifications:WorkerEnabled must be true in Production (no independent worker exists).");
        if (n.MaxAttempts is < 1 or > 50) errors.Add("Notifications:MaxAttempts must be between 1 and 50.");
        if (n.FailureReminderMinutes is < 5 or > 1440) errors.Add("Notifications:FailureReminderMinutes must be between 5 and 1440.");
        if (n.BatchSize is < 1 or > 100) errors.Add("Notifications:BatchSize must be between 1 and 100.");
        if (n.PollIntervalSeconds < 1) errors.Add("Notifications:PollIntervalSeconds must be at least 1.");
        if (n.BaseDelaySeconds < 1 || n.MaxDelaySeconds < n.BaseDelaySeconds)
            errors.Add("Notifications:BaseDelaySeconds must be at least 1 and no more than MaxDelaySeconds.");
        // One send is connect + authenticate + send + disconnect, each bounded by the SMTP
        // timeout; the hard delivery deadline (3/4 of the lease) must leave room for that.
        if (n.LeaseSeconds * 0.75 < smtp.TimeoutSeconds * 2)
            errors.Add("Notifications:LeaseSeconds must be at least 2.7 × Smtp:TimeoutSeconds, so a delivery ends well before its lease.");
        return errors;
    }

    public static List<string> ValidateAdmin(string environment, MopBoss.Server.Admin.AdminOptions admin,
        MopBoss.Server.Admin.KeyProtectionOptions keys)
    {
        var errors = new List<string>();
        var hosted = IsHosted(environment);
        if (string.IsNullOrWhiteSpace(admin.PublicOrigin))
        {
            if (hosted) errors.Add($"{environment} requires Admin:PublicOrigin (the https origin where /admin is opened).");
        }
        else if (!Uri.TryCreate(admin.PublicOrigin, UriKind.Absolute, out var uri) || uri.AbsolutePath != "/"
                 || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            errors.Add("Admin:PublicOrigin must be a bare origin such as https://www.example.com.");
        else if (hosted && uri.Scheme != Uri.UriSchemeHttps)
            errors.Add($"{environment} Admin:PublicOrigin must use https.");

        if (admin.IdleTimeoutMinutes is < 5 or > 720) errors.Add("Admin:IdleTimeoutMinutes must be between 5 and 720.");
        if (admin.AbsoluteLifetimeHours is < 1 or > 72) errors.Add("Admin:AbsoluteLifetimeHours must be between 1 and 72.");
        if (admin.IdleTimeoutMinutes > admin.AbsoluteLifetimeHours * 60)
            errors.Add("Admin:IdleTimeoutMinutes cannot be longer than Admin:AbsoluteLifetimeHours.");
        if (admin.LinkLifetimeMinutes is < 5 or > 120) errors.Add("Admin:LinkLifetimeMinutes must be between 5 and 120.");

        // Sign-in cookies and reset links are protected by these keys: they must be encrypted at rest wherever the site is hosted.
        if (string.IsNullOrWhiteSpace(keys.CertificatePath))
        {
            if (hosted)
                errors.Add($"{environment} requires DataProtection:CertificatePath (a PFX that encrypts the sign-in key ring at rest).");
        }
        else if (!File.Exists(keys.CertificatePath))
            errors.Add("DataProtection:CertificatePath does not point to a file.");
        return errors;
    }

    public static List<string> ValidateSiteRefresh(string environment, MopBoss.Server.Content.SiteOptions site)
    {
        var errors = new List<string>();
        var hasUrl = !string.IsNullOrWhiteSpace(site.RevalidateUrl);
        var hasSecret = !string.IsNullOrWhiteSpace(site.SharedSecret);
        if (hasUrl && !hasSecret)
            errors.Add("Site:RevalidateUrl needs Site:SharedSecret (the same value as the website's MOPBOSS_SITE_SECRET).");
        if (hasUrl && (!Uri.TryCreate(site.RevalidateUrl, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)))
            errors.Add("Site:RevalidateUrl must be an absolute http(s) address.");
        if (hasSecret && site.SharedSecret!.Length < 32)
            errors.Add("Site:SharedSecret must be at least 32 characters.");
        if (hasSecret && site.SharedSecret!.StartsWith("local-development-only", StringComparison.Ordinal) && IsHosted(environment))
            errors.Add($"Site:SharedSecret is the local development value; {environment} needs its own secret.");
        return errors;
    }

    /// <summary>Photos must survive redeploys: on hosted sites they live outside the app folder.</summary>
    public static List<string> ValidateMedia(string environment, MopBoss.Server.Media.MediaOptions media, string contentRoot)
    {
        var errors = new List<string>();
        if (IsHosted(environment) && string.IsNullOrWhiteSpace(media.Root))
            errors.Add($"Media:Root is required in {environment}: a folder outside the application, included in backups.");
        if (!string.IsNullOrWhiteSpace(media.Root))
        {
            if (!Path.IsPathFullyQualified(media.Root))
                errors.Add("Media:Root must be an absolute path.");
            else
            {
                var root = Path.GetFullPath(media.Root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var app = Path.GetFullPath(contentRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (root.StartsWith(app, StringComparison.OrdinalIgnoreCase) || app.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    errors.Add("Media:Root must be outside the application folder, or a redeploy could delete the photos.");
            }
        }
        if (media.MaxUploadBytes is <= 0 or > MopBoss.Server.Media.MediaController.MaxRequestBytes - 1024 * 1024)
            errors.Add("Media:MaxUploadBytes must be between 1 byte and 25 MB.");
        return errors;
    }

    public static List<string> ValidateReverseProxy(ReverseProxyOptions proxy)
    {
        var errors = new List<string>();
        foreach (var ip in proxy.KnownProxies)
            if (!IPAddress.TryParse(ip, out _))
                errors.Add($"ReverseProxy:KnownProxies contains an invalid IP address.");
        foreach (var net in proxy.KnownNetworks)
            if (!System.Net.IPNetwork.TryParse(net, out _))
                errors.Add($"ReverseProxy:KnownNetworks contains an invalid CIDR network.");
        return errors;
    }

    public static List<string> ValidateSiteOrigins(string environment, string[] origins)
    {
        var errors = new List<string>();
        if (IsHosted(environment) && origins.Length == 0)
            errors.Add($"{environment} requires Site:AllowedOrigins (the website's https origin).");
        foreach (var origin in origins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.AbsolutePath != "/")
                errors.Add("Site:AllowedOrigins entries must be bare origins such as https://www.example.com.");
            else if (IsHosted(environment) && uri.Scheme != Uri.UriSchemeHttps)
                errors.Add($"{environment} Site:AllowedOrigins must use https.");
        }
        return errors;
    }

    private static bool SameAddress(string? a, string? b) =>
        MimeKit.MailboxAddress.TryParse(a ?? "", out var x) && MimeKit.MailboxAddress.TryParse(b ?? "", out var y)
        && string.Equals(x.Address, y.Address, StringComparison.OrdinalIgnoreCase);

    private static bool TryAddress(string? value) =>
        !string.IsNullOrWhiteSpace(value) && MimeKit.MailboxAddress.TryParse(value, out _);

    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
}
