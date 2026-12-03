using Microsoft.Extensions.Configuration.Json;

namespace MopBoss.Server.Configuration;

/// <summary>
/// Optional server-side settings file for hosted sites (MOPBOSS_SETTINGS_FILE), kept outside the
/// application folder so deployments never overwrite or ship secrets. It is read after
/// appsettings*.json and before environment variables and the command line, which still win.
/// A named file that is missing or not an absolute path stops the API rather than starting
/// without its settings.
/// </summary>
public static class SettingsFile
{
    public const string Variable = "MOPBOSS_SETTINGS_FILE";

    public static void Add(IConfigurationBuilder config, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!Path.IsPathFullyQualified(path))
            throw new InvalidOperationException($"{Variable} must be an absolute path.");
        if (!File.Exists(path))
            throw new InvalidOperationException($"{Variable} names a file that does not exist or cannot be read.");

        var source = new JsonConfigurationSource { Path = path, Optional = false, ReloadOnChange = false };
        source.ResolveFileProvider();
        var sources = config.Sources;
        var afterJson = 0;
        for (var i = 0; i < sources.Count; i++)
            if (sources[i] is JsonConfigurationSource) afterJson = i + 1;
        sources.Insert(afterJson, source);
    }
}
