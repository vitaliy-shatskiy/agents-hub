using System.Net;
using System.Text;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A foreign Host is refused before any handler (DNS rebinding), a foreign Origin on a state change (CSRF).</summary>
public sealed class SiteBrowserGuardTests(LiveHubFixture hub) : IClassFixture<LiveHubFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("evil.example", 0)]
    [InlineData("localhost", 1)]
    [InlineData("127.0.0.2", 0)]
    [InlineData("attacker.localhost", 0)]
    [InlineData("localhost.", 0)]
    public async Task ForeignHost_MisdirectedBeforeAnyHandler(string host, int portOffset)
    {
        using var http = hub.TcpClient();
        foreach (var path in (string[])["/healthz", "/", "/tasks", "/assets/a.js"])
        {
            using var response = await http.GetAsync(new Uri($"http://{host}:{hub.SitePort + portOffset}{path}"), Ct);
            Assert.Equal(HttpStatusCode.MisdirectedRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task ForeignHost_ApiPost_Misdirected()
    {
        using var http = hub.TcpClient();
        using var request = hub.Post($"http://evil.example:{hub.SitePort}/auth/signin/options", "{}");
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.MisdirectedRequest, response.StatusCode);
    }

    // the guard must not lock the owner out: the installer probes 127.0.0.1, the browser uses localhost
    [Theory]
    [InlineData("localhost")]
    [InlineData("LocalHost")]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    public async Task OwnHost_Accepted(string host)
    {
        using var http = hub.TcpClient();
        using var response = await http.GetAsync(new Uri($"http://{host}:{hub.SitePort}/healthz"), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("POST", "http://evil.example")]
    [InlineData("PUT", "http://localhost:5173")]
    [InlineData("PATCH", "null")]
    [InlineData("DELETE", null)]
    [InlineData("POST", null)]
    public async Task StateChange_ForeignOrMissingOrigin_Forbidden(string method, string? origin)
    {
        using var http = hub.TcpClient();
        using var request = Request(method, "/tasks", origin);
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // positive control of the test above: the site's own origin is not refused by the guard
    [Fact]
    public async Task StateChange_OwnOrigin_NotForbidden()
    {
        using var http = hub.TcpClient();
        using var request = Request("POST", "/tasks", hub.Origin);
        using var response = await http.SendAsync(request, Ct);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.MisdirectedRequest, response.StatusCode);
    }

    // a signed-in state change without an Origin outside /graphql and /auth is answered by this guard only
    [Fact]
    public async Task Mutation_WithoutOrigin_Forbidden_OwnOrigin_Runs()
    {
        using var session = await SiteSession.SignInAsync(hub);
        using var bare = Request("POST", "/tasks", null);
        using var refused = await session.Http.SendAsync(bare, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        using var ownPost = Request("POST", "/tasks", hub.Origin);
        using var passed = await session.Http.SendAsync(ownPost, Ct);
        Assert.NotEqual(HttpStatusCode.Forbidden, passed.StatusCode);
        Assert.NotEqual(HttpStatusCode.MisdirectedRequest, passed.StatusCode);
        using var own = hub.Post("/auth/signout", "{}");
        using var signedOut = await session.Http.SendAsync(own, Ct);
        Assert.True(signedOut.IsSuccessStatusCode, $"own-origin sign-out answered {signedOut.StatusCode}");
    }

    private static HttpRequestMessage Request(string method, string path, string? origin)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path)
        { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        request.Headers.Add("X-AgentsHub-Site", "1");
        if (origin is not null)
            request.Headers.Add("Origin", origin);
        return request;
    }
}
