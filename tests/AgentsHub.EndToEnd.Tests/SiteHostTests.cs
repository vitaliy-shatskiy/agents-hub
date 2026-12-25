using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using AgentsHub.Core;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The site's listener: loopback only, off unless <c>Hub:SitePort</c> is set, gRPC on the pipe only.</summary>
public sealed class SiteHostTests(LiveHubFixture hub) : IClassFixture<LiveHubFixture>
{
    private const string Swap = "0123456789abcdef0123456789abcdef";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Site_ListensOnLoopbackOnly()
    {
        var endpoints = hub.ListeningEndpoints();
        Assert.NotEmpty(endpoints);
        Assert.All(endpoints, e => Assert.True(IPAddress.IsLoopback(e.Address), $"{e} is not loopback"));
        Assert.All(endpoints, e => Assert.Equal(IPAddress.Loopback, e.Address));
    }

    [Fact]
    public async Task Grpc_OverTcp_NotFound()
    {
        using var tcp = hub.TcpClient();
        using var tcpCall = GrpcOverTcp(hub);
        Assert.Equal(HttpStatusCode.NotFound, (await tcp.SendAsync(tcpCall, Ct)).StatusCode);

        using var pipe = hub.PipeHttpClient();
        using var pipeBody = GrpcBody();
        Assert.Equal(HttpStatusCode.OK, (await pipe.PostAsync("/agentshub.v1.Hub/Capsule", pipeBody, Ct)).StatusCode);
    }

    [Fact]
    public async Task Site_OverPipe_NotFound()
    {
        using var http = hub.PipeHttpClient();
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/healthz", Ct)).StatusCode);
    }

    [Fact]
    public async Task Static_OverPipe_NotFound()
    {
        using var http = hub.PipeHttpClient();
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/index.html", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/", Ct)).StatusCode);
    }

    [Fact]
    public async Task Healthz_OverTcp_Ok()
    {
        using var http = hub.TcpClient();
        Assert.Equal("ok", await http.GetStringAsync("/healthz", Ct));
    }

    [Fact]
    public async Task Asset_OverTcp_ServedAsItself()
    {
        using var http = hub.TcpClient();
        var r = await http.GetAsync("/assets/a.js", Ct);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("javascript", r.Content.Headers.ContentType?.MediaType, StringComparison.Ordinal);
        Assert.Equal(LiveHubFixture.AssetScript, await r.Content.ReadAsStringAsync(Ct));
        // a page route falls back to the single page
        Assert.Equal(LiveHubFixture.IndexHtml, await http.GetStringAsync("/tasks", Ct));
    }

    // a dotted page address must not read as a file name (every module of the Atlas has one)
    [Theory]
    [InlineData("/atlas/project/DM/component/hub/AgentsHub.Modules.Tasks")]
    [InlineData("/atlas/project/DM/component/hub/AgentsHub.Modules.Tasks?overlay=commits")]
    [InlineData("/atlas/data-model/Tasks.v2")]
    [InlineData("/graph/file:C:/r/a.cs")]
    public async Task DottedPagePath_OverTcp_ServesTheSinglePage(string path)
    {
        using var http = hub.TcpClient();
        using var r = await http.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("text/html", r.Content.Headers.ContentType?.MediaType);
        Assert.Equal(LiveHubFixture.IndexHtml, await r.Content.ReadAsStringAsync(Ct));
        // as any page: the headers, and no page over the pipe
        Assert.Contains("frame-ancestors 'none'", string.Join(";", r.Headers.GetValues("Content-Security-Policy")),
            StringComparison.Ordinal);
        using var pipe = hub.PipeHttpClient();
        Assert.Equal(HttpStatusCode.NotFound, (await pipe.GetAsync(path, Ct)).StatusCode);
    }

    // a missing file must not fall back to the page with 200: a stale asset link would load HTML as a script
    [Theory]
    [InlineData("/assets/nope.js")]
    [InlineData("/assets/chunks/nope.v2.js")]
    [InlineData("/nope.js")]
    [InlineData("/favicon.ico")]
    [InlineData("/auth/enroll/nope.json")]
    public async Task MissingFile_OverTcp_NotFound_NeverThePage(string path)
    {
        using var http = hub.TcpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Origin",
            hub.Origin); // past the origin check of the API paths: the answer is the endpoints'
        using var r = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.DoesNotContain(LiveHubFixture.IndexHtml, await r.Content.ReadAsStringAsync(Ct),
            StringComparison.Ordinal);
    }

    // a dotted page path must not reach a file outside the web root; sent raw, as HttpClient resolves dot segments
    [Theory]
    [InlineData("/atlas/..%2f..%2f{0}")]
    [InlineData("/atlas/..%2F{0}")]
    [InlineData("/atlas/x/%2e%2e/%2e%2e/{0}")]
    [InlineData("/atlas/x/../../../{0}")]
    [InlineData("/atlas/..%5c..%5c{0}")]
    [InlineData("/atlas/x/..\\..\\{0}")]
    public async Task DottedPath_NeverLeavesTheWebRoot(string pattern)
    {
        var name = $"outside-{Guid.NewGuid():N}.json";
        var outside = Path.Combine(Path.GetDirectoryName(hub.WebRoot)!, name);
        const string secret = "{\"outside\":\"the web root\"}";
        await File.WriteAllTextAsync(outside, secret, Ct);
        try
        {
            var answer = await RawGetAsync(string.Format(CultureInfo.InvariantCulture, pattern, name));
            var status = answer.Split(' ')[1];
            Assert.Contains(status, (string[])["200", "400", "404"], StringComparer.Ordinal);
            Assert.DoesNotContain("outside", answer, StringComparison.Ordinal);
            if (string.Equals(status, "200", StringComparison.Ordinal))
                Assert.EndsWith(LiveHubFixture.IndexHtml, answer, StringComparison.Ordinal);
            // positive control: the same reader gets a file of the web root by its own path
            Assert.EndsWith(LiveHubFixture.AssetScript, await RawGetAsync("/assets/a.js"), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(outside);
        }
    }

    /// <summary>Written to the socket as it is, with no client-side path normalisation.</summary>
    private async Task<string> RawGetAsync(string target)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, hub.SitePort, Ct);
        await using var stream = tcp.GetStream();
        await stream.WriteAsync(
            Encoding.ASCII.GetBytes(
                $"GET {target} HTTP/1.1\r\nHost: localhost:{hub.SitePort}\r\nConnection: close\r\n\r\n"), Ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(Ct);
    }

    [Fact]
    public void EveryEndpoint_CarriesExactlyOneTransportMarker()
    {
        var endpoints = ((IEndpointRouteBuilder)hub.App).DataSources.SelectMany(d => d.Endpoints).ToList();
        Assert.Contains(endpoints, e => e.Metadata.GetMetadata<PipeOnly>() is not null);
        Assert.Contains(endpoints, e => e.Metadata.GetMetadata<TcpOnly>() is not null);
        Assert.All(endpoints, e =>
            Assert.True(e.Metadata.GetMetadata<PipeOnly>() is null != e.Metadata.GetMetadata<TcpOnly>() is null,
                e.DisplayName));
    }

    [Fact]
    public async Task Authentication_RunsAfterTheTransportGate()
    {
        var validated = 0;
        await using var own = await LiveHubFixture.StartAsync(configure: b =>
            b.Services.PostConfigure<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme, o =>
            {
                var inner = o.Events.OnValidatePrincipal;
                o.Events.OnValidatePrincipal = c =>
                {
                    Interlocked.Increment(ref validated);
                    return inner(c);
                };
            }));
        using var http = own.TcpClient(new CookieContainer());
        using var passkey = new SoftPasskey();
        Assert.Equal(HttpStatusCode.NoContent, await own.EnrollAsync(http, passkey));

        var before = validated;
        using var call = GrpcOverTcp(own);
        Assert.Equal(HttpStatusCode.NotFound, (await http.SendAsync(call, Ct)).StatusCode);
        Assert.Equal(before, validated);
        // positive control: a site request carrying the cookie is authenticated
        Assert.Equal("ok", await http.GetStringAsync("/healthz", Ct));
        Assert.Equal(before + 1, validated);
    }

    [Fact]
    public async Task SitePortZero_NoTcpListener()
    {
        await using var off = await LiveHubFixture.StartAsync(0);
        Assert.Empty(off.ListeningEndpoints());
    }

    [Fact]
    public async Task SitePortUnset_NoTcpListener()
    {
        await using var plain = await TestHub.StartAsync();
        Assert.Empty(plain.ListeningEndpoints());
    }

    // catches: a site reachable before the swap's commit
    [Fact]
    public async Task SwapStart_NoTcpListener()
    {
        await using var swap = await LiveHubFixture.StartAsync(args: [$"--Hub:Swap={Swap}"]);
        Assert.Empty(swap.ListeningEndpoints());
    }

    // the pipe and the site share one server: a port another program holds must not keep the agents' hub down
    [Fact]
    public async Task SitePortBusy_HubStartsWithoutTheSite()
    {
        using var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        var port = ((IPEndPoint)holder.LocalEndpoint).Port;

        using var logs = new LogCapture();
        await using var busy = await LiveHubFixture.StartAsync(port, configure: b => b.Logging.AddProvider(logs));

        Assert.Empty(busy.ListeningEndpoints());
        Assert.Equal(0, (await AghubAsync(busy, "projects")).Exit);
        // the site's Error once, naming the port and both causes (a range Windows reserves shows nothing in netstat)
        var error = Assert.Single(logs.Entries,
            e => e.Level >= LogLevel.Error && e.Message.Contains("the site is off", StringComparison.Ordinal));
        Assert.Contains($"port {port} on 127.0.0.1 is taken", error.Message, StringComparison.Ordinal);
        Assert.Contains("excludedportrange", error.Message, StringComparison.Ordinal);
        // where the owner looks while the site (and its status) is down: aghub backup
        Assert.Contains($"warning: the site is off: port {port}", (await AghubAsync(busy, "backup")).Error,
            StringComparison.Ordinal);
        // positive control: the class fixture's free port serves the site and prints no warning
        Assert.NotEmpty(hub.ListeningEndpoints());
        Assert.DoesNotContain("the site is off", (await AghubAsync(hub, "backup")).Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SitePortBusy_Enroll_NamesThePort()
    {
        Assert.SkipUnless(EnrollTests.Elevated(),
            "the owner is an elevated session of the hub's user (D65): run the tests elevated");
        using var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        var port = ((IPEndPoint)holder.LocalEndpoint).Port;
        await using var busy = await LiveHubFixture.StartAsync(port);
        var (exit, _, error) = await AghubAsync(busy, "site enroll");
        Assert.NotEqual(0, exit);
        Assert.Contains($"port {port} on 127.0.0.1 is taken", error, StringComparison.Ordinal);
    }

    // a fixture whose free port is taken between the pick and the bind must not fail the test
    [Fact]
    public async Task FreePortTakenBeforeTheBind_FixtureStartsOnAnother()
    {
        TcpListener? holder = null;
        var taken = 0;
        try
        {
            // the hub's services are configured after its port probe and before its bind: the first pick is taken in that window
            await using var site = await LiveHubFixture.StartAsync(configure: b =>
            {
                if (holder is not null)
                    return;
                taken = int.Parse(b.Configuration["Hub:SitePort"]!, CultureInfo.InvariantCulture);
                holder = new TcpListener(IPAddress.Loopback, taken);
                holder.Start();
            });

            Assert.NotEqual(0, taken);
            Assert.NotEqual(taken, site.SitePort);
            Assert.Equal(site.SitePort, Assert.Single(site.ListeningEndpoints()).Port);
            using var http = site.TcpClient();
            Assert.Equal("ok", await http.GetStringAsync("/healthz", Ct));
            // the pipe of the first try is this hub's again
            Assert.Equal(0, (await AghubAsync(site, "projects")).Exit);
        }
        finally
        {
            holder?.Dispose();
        }
    }

    // a fixture whose port is taken before the hub's probe would start a hub without the site
    [Fact]
    public async Task FreePortTakenBeforeTheProbe_FixtureStartsOnAnother()
    {
        using var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        var taken = ((IPEndPoint)holder.LocalEndpoint).Port;
        var picks = 0;

        await using var site = await LiveHubFixture.StartAsync(pickPort: free => ++picks == 1 ? taken : free());

        Assert.Equal(2, picks);
        Assert.NotEqual(taken, site.SitePort);
        Assert.Equal(site.SitePort, Assert.Single(site.ListeningEndpoints()).Port);
    }

    [Fact]
    public async Task FreePortNeverFree_FixtureGivesUpAfterFiveTries()
    {
        using var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        var taken = ((IPEndPoint)holder.LocalEndpoint).Port;
        var picks = 0;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var never = await LiveHubFixture.StartAsync(pickPort: _ =>
            {
                picks++;
                return taken;
            });
        });

        Assert.Equal(5, picks);
        Assert.Contains("5 tries", ex.Message, StringComparison.Ordinal);
        Assert.Contains(taken.ToString(CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ipv6Probe_SocketError_NotTaken()
    {
        Assert.False(SiteOptions.Ipv6Held(1,
            (_, _) => throw new SocketException((int)SocketError.AddressNotAvailable)));
        Assert.True(SiteOptions.Ipv6Held(1, (_, _) => false)); // positive control: a held port reads as taken
    }

    private static async Task<(int Exit, string Out, string Error)> AghubAsync(LiveHubFixture site, string arguments)
    {
        var local = Directory
            .CreateDirectory(Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var info = AghubRunner.Info(site.PipeName, local);
            info.Arguments = arguments;
            return await AghubRunner.RunHereAsync(info);
        }
        finally
        {
            Directory.Delete(local, true);
        }
    }

    [Fact]
    public async Task SitePortWithoutWebRoot_Refused()
    {
        var missing = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"), "wwwroot");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await LiveHubFixture.StartAsync(webRoot: missing));
        Assert.Contains(missing, ex.Message, StringComparison.Ordinal);
    }

    private static ByteArrayContent GrpcBody()
    {
        var body = new ByteArrayContent([0, 0, 0, 0, 0]);
        body.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
        return body;
    }

    /// <summary>With the site's own origin, so the browser guard lets it reach the transport gate.</summary>
    private static HttpRequestMessage GrpcOverTcp(LiveHubFixture site)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/agentshub.v1.Hub/Capsule") { Content = GrpcBody() };
        request.Headers.Add("Origin", site.Origin);
        return request;
    }
}
