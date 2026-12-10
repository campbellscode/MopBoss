using System.Net;

namespace MopBoss.Server.Configuration;

/// <summary>
/// On the hosted development site IIS runs the API as the <c>/api</c> child application of the
/// website (dev.mopboss513). IIS then reports <c>PathBase = "/api"</c> and strips it from the path,
/// while every API route, cookie and link uses full paths (<c>/api/...</c>). The prefix is put back so
/// the API behaves exactly as when it owns the whole host.
/// Photos (<c>/media/...</c>) and health checks (<c>/health/...</c>) live outside <c>/api</c>; IIS
/// forwards them over the loopback address as <c>/api/media/...</c> and <c>/api/health/...</c>, and
/// for those the prefix is dropped instead. Without a path base (Kestrel, tests, a site root) nothing changes.
/// </summary>
public static class IisChildApplication
{
    public static void RestoreFullPath(HttpRequest request)
    {
        if (!request.PathBase.HasValue) return;
        if (!request.Path.StartsWithSegments("/media") && !request.Path.StartsWithSegments("/health"))
            request.Path = request.PathBase.Add(request.Path);
        request.PathBase = PathString.Empty;
    }

    /// <summary>
    /// Server-to-server calls on this machine (the website reading content, checks) use plain http
    /// on a loopback address and must not be redirected to the public https address.
    /// </summary>
    public static bool IsLocalPlainHttp(HttpContext context) =>
        !context.Request.IsHttps && context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);
}
