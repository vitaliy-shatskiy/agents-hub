using System.Globalization;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Site;
using AgentsHub.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AgentsHub.TestSupport;

/// <summary>
/// The hub core in this process with its site on: a temp database, a pipe of its own, a free loopback port (never the installed default), a temp web root and a fake clock (<see cref="Time" />, starting now).
/// As a class fixture it starts in Production. Dispose stops the core and deletes its directory.
/// </summary>
public sealed class LiveHubFixture : IAsyncLifetime
{
    public const string AssetScript = "export const a = 1;\n";

    public const string IndexHtml = "<!doctype html><title>test site</title>";

    public const string ViewerQuery = "query ViewerQuery { viewer { name } }";

    public const string ChangesSubscription =
        "subscription Changes($after: Long!) { changes(afterSeq: $after) { seq entity truncated } }";

    /// <summary>
    ///     How many free ports a start tries. The pick does not hold its port, and the hub binds it only at the end of its
    ///     start
    ///     (after the migration and the queue replay): any loopback socket of the machine can take it in between - another
    ///     fixture's pick,
    ///     a test's own listener, a client connection's local end.
    /// </summary>
    public const int PortTries = 5;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;

    /// <summary>The id of <see cref="ViewerQuery" />: its SHA-256 in lowercase hex, as the relay compiler writes it.</summary>
    public static string ViewerQueryId { get; } = Sha256(ViewerQuery);

    public static string ChangesSubscriptionId { get; } = Sha256(ChangesSubscription);

    public string PipeName { get; } = $"agents-hub-test-{Guid.NewGuid():N}";

    /// <summary>The site's port; 0 when the site is off.</summary>
    public int SitePort { get; private set; }

    public string WebRoot { get; private set; } = "";

    public string DataPath => Path.Combine(_root, "hub.db");

    public WebApplication App => _app ?? throw new InvalidOperationException("the hub is not started");

    public FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);

    public string Origin => $"http://localhost:{SitePort}";

    public ValueTask InitializeAsync()
    {
        return new ValueTask(StartCoreAsync(null, "Production", null, null, null, null));
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    private static string Sha256(string text)
    {
        return Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>
    ///     A POST of <paramref name="json" /> to <paramref name="path" />: with the site header unless
    ///     <paramref name="siteHeader" />
    ///     is false, with the <c>Origin</c> <paramref name="origin" /> (the site's when null).
    /// </summary>
    public HttpRequestMessage Post(string path, string json, bool siteHeader = true, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (siteHeader)
            request.Headers.Add("X-AgentsHub-Site", "1");
        request.Headers.Add("Origin", origin ?? Origin);
        return request;
    }

    public async Task<HttpStatusCode> EnrollAsync(HttpClient http, SoftPasskey passkey)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(passkey);
        var link = await App.Services.GetRequiredService<ISiteService>()
            .IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), ChangeContext.Owner, CancellationToken.None);
        var token = JsonSerializer.Serialize(link.Token);
        using var ask = Post("/auth/enroll/options", $"{{\"token\":{token}}}");
        using var options = await http.SendAsync(ask);
        if (options.StatusCode != HttpStatusCode.OK)
            return options.StatusCode;
        var credential = passkey.CreateAttestation(await options.Content.ReadAsStringAsync(), Origin);
        using var complete = Post("/auth/enroll/complete", $"{{\"token\":{token},\"credential\":{credential}}}");
        using var done = await http.SendAsync(complete);
        return done.StatusCode;
    }

    public async Task<HttpResponseMessage> SignInAsync(HttpClient http, SoftPasskey passkey, string? returnPath = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(passkey);
        using var ask = Post("/auth/signin/options", "{}");
        using var options = await http.SendAsync(ask);
        options.EnsureSuccessStatusCode();
        var credential = passkey.CreateAssertion(await options.Content.ReadAsStringAsync(), Origin);
        using var complete = Post("/auth/signin/complete",
            $"{{\"credential\":{credential},\"returnUrl\":{JsonSerializer.Serialize(returnPath)}}}");
        return await http.SendAsync(complete);
    }

    public async Task<(HttpStatusCode Status, JsonNode? Body)> GraphqlAsync(HttpClient http, string body)
    {
        ArgumentNullException.ThrowIfNull(http);
        using var request = Post("/graphql", body);
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length > 0 && text[0] == '{' ? JsonNode.Parse(text) : null);
    }

    public async Task<(ClientWebSocket? Socket, HttpStatusCode Status)> WebSocketAsync(CookieContainer? cookies,
        string? origin = null,
        string protocol = "graphql-transport-ws")
    {
        var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol(protocol);
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.SetRequestHeader("Origin", origin ?? Origin);
        if (cookies?.GetCookieHeader(new Uri(Origin)) is { Length: > 0 } cookie)
            socket.Options.SetRequestHeader("Cookie", cookie);
        try
        {
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{SitePort}/graphql"), CancellationToken.None);
            return (socket, socket.HttpStatusCode);
        }
        catch (WebSocketException)
        {
            var status = socket.HttpStatusCode;
            socket.Dispose();
            return (null, status);
        }
    }

    public string? Text(string sql, params (string Name, object Value)[] parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        using var c = HubDb.Open(new HubDbOptions { Path = DataPath }, true);
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        return cmd.ExecuteScalar() as string;
    }

    public CookieContainer Copy(CookieContainer cookies)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        var copy = new CookieContainer();
        copy.Add(cookies.GetCookies(new Uri(Origin)));
        return copy;
    }

    public long Scalar(string sql, params (string Name, object Value)[] parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        using var c = HubDb.Open(new HubDbOptions { Path = DataPath }, true);
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>A started hub.</summary>
    /// <param name="sitePort">The site's port; null: a free one, never <c>Hub:SitePort</c>'s installed default.</param>
    /// <param name="environment">The host environment.</param>
    /// <param name="webRoot">The site's web root; null: the temp one with the two test files.</param>
    /// <param name="args">More machine config, as command-line arguments.</param>
    /// <param name="configure">More services, registered after the hub's own (a test-only GraphQL type).</param>
    /// <param name="pickPort">A test of this fixture only: the pick of a free port, given the fixture's own pick.</param>
    /// <exception cref="InvalidOperationException">
    ///     No free port stayed free until the hub bound it, in
    ///     <see cref="PortTries" /> tries.
    /// </exception>
    public static async Task<LiveHubFixture> StartAsync(int? sitePort = null, string environment = "Production",
        string? webRoot = null,
        IReadOnlyList<string>? args = null, Action<WebApplicationBuilder>? configure = null,
        Func<Func<int>, int>? pickPort = null)
    {
        var hub = new LiveHubFixture();
        try
        {
            await hub.StartCoreAsync(sitePort, environment, webRoot, args, configure, pickPort);
            return hub;
        }
        catch
        {
            await hub.DisposeAsync();
            throw;
        }
    }

    private async Task StartCoreAsync(int? sitePort, string environment, string? webRoot, IReadOnlyList<string>? args,
        Action<WebApplicationBuilder>? configure,
        Func<Func<int>, int>? pickPort)
    {
        Directory.CreateDirectory(_root);
        WebRoot = webRoot ?? WriteWebRoot(Path.Combine(_root, "wwwroot"));
        for (var attempt = 1; ; attempt++)
        {
            SitePort = sitePort ?? pickPort?.Invoke(FreePort) ?? FreePort();
            _app = Program.Build([
                $"--Hub:PipeName={PipeName}", $"--Hub:DataPath={DataPath}", $"--Hub:SitePort={SitePort}",
                $"--Hub:WebRoot={WebRoot}", $"--environment={environment}", "--Logging:LogLevel:Default=Warning",
                .. args ?? []
            ], b =>
            {
                b.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Time));
                LazyGraphql.Apply(b);
                configure?.Invoke(b);
            });
            await HubTemplate.PlaceAsync(_app.Services);
            // a port the test names is the test's own: taken, that hub starts without the site, which is what the test reads
            if (sitePort is not null)
            {
                await _app.StartAsync();
                return;
            }

            // the picked port was lost before the hub's own probe (that hub would start without the site) or before its bind (the start
            // fails): the next try takes another port and builds the hub again, over the same database and pipe
            Exception? lost = null;
            if (_app.Services.GetRequiredService<SiteOptions>().BusyPort is null)
                try
                {
                    await _app.StartAsync();
                    return;
                }
                catch (IOException ex) when (ex.InnerException is AddressInUseException)
                {
                    lost = ex;
                }

            if (attempt == PortTries)
                throw new InvalidOperationException(
                    $"no free loopback port stayed free until the hub bound it, in {PortTries} tries (the last: {SitePort})",
                    lost);
            await _app.StopAsync();
            await _app.DisposeAsync();
            _app = null;
        }
    }

    /// <summary>
    ///     An HTTP/1.1 client of the site: the host is <c>localhost</c> (the site's origin), the connection goes to 127.0.0.1;
    ///     it
    ///     keeps the cookies the site sets in <paramref name="cookies" /> (none kept when null).
    /// </summary>
    public HttpClient TcpClient(CookieContainer? cookies = null)
    {
        var port = SitePort;
        return new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = cookies is not null,
            CookieContainer = cookies ?? new CookieContainer(),
            ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
                { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), ct);
                    return new NetworkStream(socket, true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        })
        { BaseAddress = new Uri($"http://localhost:{port}") };
    }

    public HttpClient PipeHttpClient()
    {
        var pipeName = PipeName;
        return new HttpClient(new SocketsHttpHandler
        {
            ConnectCallback = async (_, ct) =>
            {
                var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                try
                {
                    await pipe.ConnectAsync(ct);
                    return pipe;
                }
                catch
                {
                    await pipe.DisposeAsync();
                    throw;
                }
            }
        })
        {
            BaseAddress = new Uri("http://localhost"),
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact
        };
    }

    public IReadOnlyList<IPEndPoint> ListeningEndpoints()
    {
        return TcpEndpoints(App);
    }

    public static IReadOnlyList<IPEndPoint> TcpEndpoints(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ??
                        [];
        return
        [
            .. addresses.Select(a => new Uri(a)).Where(u => u.Host != "pipe").Select(u => IPEndPoint.Parse(u.Authority))
        ];
    }

    private static int FreePort()
    {
        while (true)
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            if (port != SiteOptions.DefaultPort)
                return port;
        }
    }

    private static string WriteWebRoot(string dir)
    {
        Directory.CreateDirectory(Path.Combine(dir, "assets"));
        File.WriteAllText(Path.Combine(dir, "index.html"), IndexHtml);
        File.WriteAllText(Path.Combine(dir, "assets", "a.js"), AssetScript);
        File.WriteAllText(Path.Combine(dir, "persisted-operations.json"),
            JsonSerializer.Serialize(new Dictionary<string, string>
            { [ViewerQueryId] = ViewerQuery, [ChangesSubscriptionId] = ChangesSubscription }));
        return dir;
    }
}