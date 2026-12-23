using AgentsHub.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace AgentsHub.Site.Tests;

public sealed class SiteBrowserGuardTests
{
    private const int Port = 18960;
    private static readonly SiteOptions Site = new(Port, "wwwroot");

    [Theory]
    [InlineData("localhost:18960", true)]
    [InlineData("LOCALHOST:18960", true)]
    [InlineData("127.0.0.1:18960", true)]
    [InlineData("[::1]:18960", true)]
    [InlineData("localhost", false)]
    [InlineData("localhost:18961", false)]
    [InlineData("localhost:abc", false)]
    [InlineData("localhost:18960:1", false)]
    [InlineData("localhost.:18960", false)]
    [InlineData("evil.example:18960", false)]
    [InlineData("127.0.0.2:18960", false)]
    [InlineData("0.0.0.0:18960", false)]
    [InlineData("[::ffff:127.0.0.1]:18960", false)]
    [InlineData("", false)]
    public void OwnHost_DecidesByNameAndPort(string host, bool own)
    {
        Assert.Equal(own, SiteBrowserGuard.OwnHost(new HostString(host), Port));
    }

    [Fact]
    public void OwnHost_FollowsConfiguredPort()
    {
        Assert.True(SiteBrowserGuard.OwnHost(new HostString("localhost:40123"), 40123));
        Assert.False(SiteBrowserGuard.OwnHost(new HostString("localhost:18960"), 40123));
    }

    [Theory]
    [InlineData("http://localhost:18960", true)]
    [InlineData("http://localhost:18960/", false)]
    [InlineData("HTTP://LOCALHOST:18960", false)]
    [InlineData("http://127.0.0.1:18960", false)]
    [InlineData("https://localhost:18960", false)]
    [InlineData("http://localhost:5173", false)]
    [InlineData("null", false)]
    [InlineData("", false)]
    public void OwnOrigin_ExactSiteOriginOnly(string origin, bool own)
    {
        Assert.Equal(own, SiteBrowserGuard.OwnOrigin(new StringValues(origin), Site));
    }

    [Fact]
    public void OwnOrigin_MissingOrTwo_Refused()
    {
        Assert.False(SiteBrowserGuard.OwnOrigin(StringValues.Empty, Site));
        Assert.False(SiteBrowserGuard.OwnOrigin(new StringValues([Site.Origin, Site.Origin]), Site));
    }

    [Theory]
    [InlineData("GET", null, null)]
    [InlineData("HEAD", null, null)]
    [InlineData("OPTIONS", null, null)]
    [InlineData("POST", "http://localhost:18960", null)]
    [InlineData("POST", null, 403)]
    [InlineData("PUT", "http://evil.example", 403)]
    [InlineData("PATCH", "null", 403)]
    [InlineData("DELETE", null, 403)]
    [InlineData("PROPFIND", null, 403)]
    public void Refusal_ByMethodAndOrigin(string method, string? origin, int? status)
    {
        var request = new DefaultHttpContext().Request;
        request.Method = method;
        request.Host = new HostString("localhost", Port);
        if (origin is not null)
            request.Headers.Origin = origin;
        Assert.Equal(status, SiteBrowserGuard.Refusal(request, Site));
    }

    [Fact]
    public void Refusal_ForeignHost_Misdirected_EvenWithOwnOrigin()
    {
        var request = new DefaultHttpContext().Request;
        request.Method = "POST";
        request.Host = new HostString("evil.example", Port);
        request.Headers.Origin = Site.Origin;
        Assert.Equal(StatusCodes.Status421MisdirectedRequest, SiteBrowserGuard.Refusal(request, Site));
    }
}
