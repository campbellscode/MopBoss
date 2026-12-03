using System.Net;

namespace MopBoss.Server.Configuration;

/// <summary>
/// Whether a SQL Server data source is on this same machine. Production may skip validating
/// the SQL Server certificate only for such a server: the connection is still encrypted, and
/// it never crosses a network where the certificate check would matter. A remote server must
/// always present a certificate this machine trusts.
/// </summary>
public static class SqlLocality
{
    /// <summary>
    /// True for localhost, 127.0.0.1, ::1, ".", "(local)", "(localdb)" and this computer's name,
    /// with or without a protocol prefix (tcp:, np:, lpc:, admin:), an instance name or a port.
    /// </summary>
    public static bool IsSameMachine(string? dataSource)
    {
        if (string.IsNullOrWhiteSpace(dataSource)) return false;
        var s = dataSource.Trim();

        foreach (var prefix in new[] { "tcp:", "np:", "lpc:", "admin:" })
        {
            if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                if (prefix == "lpc:") return true; // shared memory only exists on this machine
                s = s[prefix.Length..];
                break;
            }
        }

        // Named pipe: \\host\pipe\...
        if (s.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var end = s.IndexOf('\\', 2);
            s = end < 0 ? s[2..] : s[2..end];
        }
        else
        {
            var comma = s.LastIndexOf(',');
            if (comma >= 0) s = s[..comma];          // port
            var slash = s.IndexOf('\\');
            if (slash >= 0) s = s[..slash];          // instance
        }

        var host = s.Trim().Trim('[', ']');
        if (host.Length == 0) return false;
        if (host is "." || host.Equals("(local)", StringComparison.OrdinalIgnoreCase)
            || host.Equals("(localdb)", StringComparison.OrdinalIgnoreCase)
            || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            return true;
        return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
    }
}
