using System.Net;
using Microsoft.AspNetCore.Http;
using MopBoss.Server.Configuration;

namespace MopBoss.Server.Tests;

public class IisChildApplicationTests
{
    private static HttpRequest Request(string pathBase, string path)
    {
        var context = new DefaultHttpContext();
        context.Request.PathBase = pathBase;
        context.Request.Path = path;
        return context.Request;
    }

    [Theory]
    [InlineData("/api", "/admin/auth/session", "/api/admin/auth/session")]
    [InlineData("/api", "/content", "/api/content")]
    [InlineData("/api", "/admin/media/5", "/api/admin/media/5")]
    [InlineData("/api", "", "/api")]
    [InlineData("/api", "/media/abc", "/media/abc")]
    [InlineData("/api", "/health/ready", "/health/ready")]
    [InlineData("", "/api/content", "/api/content")]
    [InlineData("", "/media/abc", "/media/abc")]
    public void Restores_the_path_the_routes_expect(string pathBase, string path, string expected)
    {
        var request = Request(pathBase, path);
        IisChildApplication.RestoreFullPath(request);
        Assert.Equal(expected, request.Path.Value ?? "");
        Assert.False(request.PathBase.HasValue);
    }

    [Theory]
    [InlineData("127.0.0.1", false, true)]
    [InlineData("::1", false, true)]
    [InlineData("127.0.0.1", true, false)]
    [InlineData("203.0.113.7", false, false)]
    public void Only_plain_http_from_this_machine_skips_https_redirection(string ip, bool https, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        context.Request.Scheme = https ? "https" : "http";
        Assert.Equal(expected, IisChildApplication.IsLocalPlainHttp(context));
    }

    [Fact]
    public async Task The_whole_pipeline_routes_requests_under_the_api_path_base()
    {
        // IIS hands the /api child application PathBase=/api, Path=/content (TestServer does the
        // same for a base address with a path). Routing must see the restored /api/content.
        using var factory = new QuoteApiFactory();
        var server = factory.Server;
        server.BaseAddress = new Uri("https://localhost/api/");
        using var client = server.CreateClient();
        var response = await client.GetAsync("content");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
