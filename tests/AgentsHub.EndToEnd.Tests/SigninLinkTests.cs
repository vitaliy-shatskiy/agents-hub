using System.Buffers.Text;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentsHub.Core;
using AgentsHub.Site;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The agent's read-only sign-in link: minted by the elevated owner only, redeemed once, refused every write
///     (<see cref="ReadOnlySession" />).
/// </summary>
public sealed partial class SigninLinkTests(LiveHubFixture hub) : IClassFixture<LiveHubFixture>, IDisposable
{
    private const string Links = "SELECT count(*) FROM site_SigninLink";
    private static readonly TimeSpan Wait = TestTimeouts.Hang;

    private readonly string _tmp = Directory
        .CreateDirectory(Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"))).FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Directory.Delete(_tmp, true);
    }

    [Fact]
    public async Task SigninLink_NotOwner_Refused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the owner rule reads the pipe client's token");
        var before = hub.Scalar(Links);
        var stem = Path.Combine(_tmp, "restricted");
        var (script, output, error) = (stem + ".cmd", stem + ".out", stem + ".err");
        await File.WriteAllLinesAsync(script,
        [
            "@echo off", "chcp 65001 >nul", $"set \"AGHUB_PIPE={hub.PipeName}\"", $"set \"LOCALAPPDATA={_tmp}\"",
            $"\"{AghubRunner.Exe}\" site signin-link >\"{output}\" 2>\"{error}\"", "exit /b %ERRORLEVEL%"
        ], new UTF8Encoding(false), Ct);

        var exit = OperatingSystem.IsWindows()
            ? await RestrictedProcess.RunAsync($"cmd.exe /d /c \"{script}\"", Ct)
            : -1;

        Assert.Equal(1, exit);
        Assert.StartsWith("error: only the owner prints a read-only site sign-in link",
            await File.ReadAllTextAsync(error, Ct), StringComparison.Ordinal);
        Assert.Equal("", await File.ReadAllTextAsync(output, Ct));
        Assert.Equal(before, hub.Scalar(Links));
    }

    // positive control of the owner rule, end to end: the elevated owner's printed link opens a read-only session
    [Fact]
    public async Task SigninLink_Owner_PrintsALinkThatRedeems()
    {
        Assert.SkipUnless(EnrollTests.Elevated(),
            "the owner is an elevated session of the hub's user (D65): run the tests elevated");
        await hub.App.Services.GetRequiredService<ISiteService>().EnsureUserAsync(ChangeContext.Owner, Ct);
        var before = hub.Scalar(Links);
        var info = AghubRunner.Info(hub.PipeName, _tmp);
        info.Arguments = "site signin-link --minutes 30";
        var (exit, stdout, stderr) = await AghubRunner.RunAsync(info);

        Assert.True(exit == 0, stderr);
        var printed = Regex.Match(stdout,
            $"^signinLink\\{{url,access,minutes,expires\\}}: \"(?<url>{Regex.Escape(hub.Origin)}/signin-link\\?token=[A-Za-z0-9_-]{{43}})\",read-only,30,\"\\d\\d\\.\\d\\d\\.\\d{{4}} \\d\\d:\\d\\d\"\n\\z",
            RegexOptions.None, Wait);
        Assert.True(printed.Success, stdout);
        Assert.Equal(before + 1, hub.Scalar(Links));
        using var http = hub.TcpClient(new CookieContainer());
        using var redeemed = await http.GetAsync(new Uri(printed.Groups["url"].Value), Ct);
        Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
    }

    [Fact]
    public async Task Redeem_Once_SecondUseRefused()
    {
        var token = await IssueAsync(hub);
        var cookies = new CookieContainer();
        using var first = hub.TcpClient(cookies);
        using var redeemed = await first.GetAsync(Redeem(token), Ct);
        Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
        Assert.Equal("/tasks", redeemed.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK,
            (await hub.GraphqlAsync(first, Persisted(LiveHubFixture.ViewerQueryId))).Status);

        using var second = hub.TcpClient(new CookieContainer());
        using var again = await second.GetAsync(Redeem(token), Ct);
        Assert.Equal(HttpStatusCode.Gone, again.StatusCode);
        Assert.False(again.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await hub.GraphqlAsync(second, Persisted(LiveHubFixture.ViewerQueryId))).Status);
    }

    [Fact]
    public async Task Redeem_Expired_Refused()
    {
        await using var own = await LiveHubFixture.StartAsync();
        var token = await IssueAsync(own, 5);
        own.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromMilliseconds(1));
        using var http = own.TcpClient(new CookieContainer());
        using var late = await http.GetAsync(Redeem(token), Ct);
        Assert.Equal(HttpStatusCode.Gone, late.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await own.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId))).Status);
    }

    [Theory]
    [InlineData("//evil.example/x")]
    [InlineData("https://evil.example/")]
    [InlineData("/\\evil.example")]
    [InlineData("javascript:alert(1)")]
    [InlineData("tasks")]
    public async Task Redeem_NextOffOrigin_Refused_LinkStaysLive(string next)
    {
        var token = await IssueAsync(hub);
        using var http = hub.TcpClient(new CookieContainer());
        using var refused = await http.GetAsync(Redeem(token, next), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Null(refused.Headers.Location);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await hub.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId))).Status);

        using var inside = await http.GetAsync(Redeem(token, "/tasks/DM-1?view=board"), Ct);
        Assert.Equal(HttpStatusCode.Redirect, inside.StatusCode);
        Assert.Equal("/tasks/DM-1?view=board", inside.Headers.Location?.OriginalString);
    }

    // the read-only session reads what the owner reads, answer for answer: tasks, the activity, projects, facts and the graph
    [Fact]
    public async Task ReadOnly_ReadsLikeTheOwner()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var ubt = await SeededAsync(dev);
        await ubt.CreateTaskAsync(new NewTask("DM", "read me"), ChangeContext.Owner, Ct);
        using var owner = await SiteSession.SignInAsync(dev);
        var (agent, _) = await ReadOnlyAsync(dev);
        using (agent)
        {
            string[] reads =
            [
                "{ hubStatus { version queue { waiting rejected } } }",
                "{ projects { edges { node { key name } } } }",
                "{ tasks(filter: {}) { totalCount edges { node { displayId title } } } }",
                "{ taskCounts(filter: {}) { __typename } }",
                "{ activity { edges { node { __typename } } } }",
                "{ waitingForMe { totalCount } }",
                "{ memoryEnabled }",
                "{ facts(filter: { scope: {} }) { totalCount } }",
                "{ memoryCards(scope: {}) { totalCount } }",
                "{ memoryDirectories { __typename } }",
                "{ graphSearch(text: \"DM-1\") { capped } }",
                "{ graphWalk(focus: \"task:DM-1\", mode: NEIGHBOURHOOD, depth: 1) { __typename } }"
            ];
            foreach (var read in reads)
            {
                var mine = await owner.QueryAsync(read);
                var (status, theirs) = await TextAsync(dev, agent, read);
                Assert.Equal(HttpStatusCode.OK, status);
                Assert.NotEqual(ReadOnlySession.Code, Code(theirs), StringComparer.Ordinal);
                Assert.Equal(mine?.ToJsonString(), theirs?.ToJsonString());
            }

            var tasks = (await TextAsync(dev, agent, reads[2])).Body;
            Assert.Equal(1, tasks?["data"]?["tasks"]?["totalCount"]?.GetValue<int>());
        }
    }

    // subscriptions work for the read-only session; a mutation over its socket is refused by the same rule
    [Fact]
    public async Task ReadOnly_SubscribesOverTheSocket_MutationThereRefused()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var ubt = await SeededAsync(dev);
        var (agent, cookies) = await ReadOnlyAsync(dev);
        agent.Dispose();
        var (socket, handshake) = await dev.WebSocketAsync(cookies);
        Assert.True(socket is not null, $"handshake {handshake}");
        using (socket)
        {
            await SendAsync(socket, new JsonObject { ["type"] = "connection_init", ["payload"] = new JsonObject() });
            Assert.Equal("connection_ack", (await NextAsync(socket))["type"]?.GetValue<string>());
            var from = dev.Scalar("SELECT max(Seq) FROM log_Change");
            await SubscribeAsync(socket, "1", $"subscription {{ changes(afterSeq: {from}) {{ seq entity }} }}");
            await ubt.CreateTaskAsync(new NewTask("DM", "live"), ChangeContext.Owner, Ct);
            Assert.True((await NextAsync(socket))["payload"]?["data"]?["changes"]?["seq"]?.GetValue<long>() > from);

            await SubscribeAsync(socket, "2",
                "mutation { createTask(input: { project: \"DM\", title: \"over the socket\" }, key: \"k2\") { id } }");
            JsonNode refused;
            do
            {
                refused = await NextAsync(socket);
            } while (!string.Equals(refused["id"]?.GetValue<string>(), "2", StringComparison.Ordinal));

            Assert.Contains(ReadOnlySession.Code, refused.ToJsonString(), StringComparison.Ordinal);
            Assert.Equal(1L, dev.Scalar("SELECT count(*) FROM ubt_Task"));
        }
    }

    // the agent's sign-out ends its own session only: no stamp rotates, the owner stays signed in
    [Fact]
    public async Task ReadOnly_SignOut_EndsOnlyItself()
    {
        await using var site = await LiveHubFixture.StartAsync();
        using var owner = await SiteSession.SignInAsync(site);
        var (agent, _) = await ReadOnlyAsync(site);
        using (agent)
        {
            var stamp = site.Text("SELECT Stamp FROM site_UserStamp");
            using var signOut = site.Post("/auth/signout", "{}");
            Assert.Equal(HttpStatusCode.NoContent, (await agent.SendAsync(signOut, Ct)).StatusCode);
            Assert.Equal(stamp, site.Text("SELECT Stamp FROM site_UserStamp"));
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await site.GraphqlAsync(agent, Persisted(LiveHubFixture.ViewerQueryId))).Status);
            site.Time.Advance(SiteHosting.StampCheck + TimeSpan.FromSeconds(1));
            Assert.Equal(HttpStatusCode.OK,
                (await site.GraphqlAsync(owner.Http, Persisted(LiveHubFixture.ViewerQueryId))).Status);
        }
    }

    [Fact]
    public async Task ReadOnly_SurvivesTheStampCheck()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        await SeededAsync(dev);
        var (agent, _) = await ReadOnlyAsync(dev, 30);
        using (agent)
        {
            dev.Time.Advance(SiteHosting.StampCheck + TimeSpan.FromSeconds(1));
            var (status, body) = await TextAsync(dev, agent,
                "mutation { createTask(input: { project: \"DM\", title: \"after the check\" }, key: \"k3\") { id } }");
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(ReadOnlySession.Code, Code(body));
            Assert.NotNull(
                (await TextAsync(dev, agent, "{ viewer { readOnlyUntil } }")).Body?["data"]?["viewer"]?
                ["readOnlyUntil"]);
            Assert.Equal(0L, dev.Scalar("SELECT count(*) FROM ubt_Task"));
        }
    }

    // the session ends at the link's own expiry, however late the link was redeemed: nothing of one mint works past mint + N
    [Fact]
    public async Task ReadOnly_EndsAtTheLinksExpiry_HoweverLateItWasRedeemed()
    {
        await using var site = await LiveHubFixture.StartAsync();
        var token = await IssueAsync(site, 10);
        site.Time.Advance(TimeSpan.FromMinutes(4));
        var cookies = new CookieContainer();
        var agent = site.TcpClient(cookies);
        using (agent)
        {
            using var redeemed = await agent.GetAsync(Redeem(token), Ct);
            Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
            site.Time.Advance(TimeSpan.FromMinutes(5));
            Assert.Equal(HttpStatusCode.OK,
                (await site.GraphqlAsync(agent, Persisted(LiveHubFixture.ViewerQueryId))).Status);
            site.Time.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await site.GraphqlAsync(agent, Persisted(LiveHubFixture.ViewerQueryId))).Status);
            var (socket, status) = await site.WebSocketAsync(cookies);
            socket?.Dispose();
            Assert.Equal(HttpStatusCode.Unauthorized, status);
        }
    }

    // the shell's marker reads viewer.readOnlyUntil: the session's end for the agent, null for the owner
    [Fact]
    public async Task Viewer_ReadOnlyUntil_OnlyForTheAgent()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        using var owner = await SiteSession.SignInAsync(dev);
        var start = dev.Time.GetUtcNow();
        var (agent, _) = await ReadOnlyAsync(dev, 45);
        using (agent)
        {
            var until =
                (await TextAsync(dev, agent, "{ viewer { name readOnlyUntil } }")).Body?["data"]?["viewer"]?
                ["readOnlyUntil"]?.GetValue<DateTimeOffset>();
            Assert.Equal(start + TimeSpan.FromMinutes(45), until!.Value, TimeSpan.FromSeconds(1));
            Assert.Null(
                (await owner.QueryAsync("{ viewer { name readOnlyUntil } }"))?["data"]?["viewer"]?["readOnlyUntil"]);
        }
    }

    // minting and redeeming write one change-log row each; neither the token nor its hash reaches a log
    [Fact]
    public async Task SigninLink_Audit_OneRowEach_NoTokenAnywhere()
    {
        using var logs = new LogCapture();
        await using var site = await LiveHubFixture.StartAsync(args: ["--Logging:LogLevel:Default=Trace"],
            configure: b => b.Logging.AddProvider(logs));
        await site.App.Services.GetRequiredService<ISiteService>().EnsureUserAsync(ChangeContext.Owner, Ct);
        var seq = site.Scalar("SELECT coalesce(max(Seq), 0) FROM log_Change");
        var token = (await site.App.Services.GetRequiredService<ISiteService>()
            .IssueSigninLinkAsync(20, null, ChangeContext.Owner, Ct)).Token;
        Assert.Equal(1L, site.Scalar("SELECT count(*) FROM log_Change WHERE Seq > $s", ("$s", seq)));
        Assert.Equal("create",
            site.Text("SELECT Op FROM log_Change WHERE Seq > $s AND Entity = 'signin-link'", ("$s", seq)));
        var minted = site.Text("SELECT After FROM log_Change WHERE Seq > $s", ("$s", seq))!;
        Assert.Contains("\"access\":\"read-only\"", minted, StringComparison.Ordinal);

        var after = site.Scalar("SELECT max(Seq) FROM log_Change");
        using var http = site.TcpClient(new CookieContainer());
        using var redeemed = await http.GetAsync(Redeem(token), Ct);
        Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
        Assert.Equal(1L, site.Scalar("SELECT count(*) FROM log_Change WHERE Seq > $s", ("$s", after)));
        Assert.Equal("update",
            site.Text("SELECT Op FROM log_Change WHERE Seq > $s AND Entity = 'signin-link'", ("$s", after)));
        Assert.StartsWith($"site:{ReadOnlySession.SessionPrefix}",
            site.Text("SELECT Session FROM log_Change WHERE Seq > $s", ("$s", after)), StringComparison.Ordinal);
        Assert.NotEqual(0L,
            site.Scalar("SELECT count(*) FROM site_SigninLink WHERE SessionUntil IS NOT NULL AND UsedAt IS NOT NULL"));

        var hash = SHA256.HashData(Base64Url.DecodeFromChars(token));
        Assert.Equal(1L, site.Scalar("SELECT count(*) FROM site_SigninLinkSecret WHERE TokenHash = $h", ("$h", hash)));
        string[] forms =
        [
            token, Convert.ToHexString(hash), Convert.ToHexStringLower(hash), Convert.ToBase64String(hash),
            Base64Url.EncodeToString(hash)
        ];
        var logged =
            site.Text("SELECT group_concat(coalesce(After, '') || coalesce(Changed, ''), '|') FROM log_Change") ?? "";
        var hostLog = string.Join("\n", logs.Entries.Select(e => e.Message));
        Assert.NotEmpty(logs.Entries); // positive control: the capture saw the host at all
        foreach (var form in forms)
        {
            Assert.DoesNotContain(form, logged, StringComparison.Ordinal);
            Assert.DoesNotContain(form, hostLog, StringComparison.Ordinal);
        }
    }

    private static async Task<string> IssueAsync(LiveHubFixture site, int minutes = 120)
    {
        var service = site.App.Services.GetRequiredService<ISiteService>();
        await service.EnsureUserAsync(ChangeContext.Owner, Ct);
        return (await service.IssueSigninLinkAsync(minutes, null, ChangeContext.Owner, Ct)).Token;
    }

    /// <summary>A link issued and redeemed.</summary>
    private static async Task<(HttpClient Http, CookieContainer Cookies)> ReadOnlyAsync(LiveHubFixture site,
        int minutes = 120)
    {
        var token = await IssueAsync(site, minutes);
        var cookies = new CookieContainer();
        var http = site.TcpClient(cookies);
        using var redeemed = await http.GetAsync(Redeem(token), Ct);
        Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
        return (http, cookies);
    }

    private static async Task<IUbtService> SeededAsync(LiveHubFixture site)
    {
        var ubt = site.App.Services.GetRequiredService<IUbtService>();
        await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "DM", "Demo"),
            ChangeContext.Owner, Ct);
        return ubt;
    }

    private static Uri Redeem(string token, string? next = null)
    {
        return new Uri(
            $"{ReadOnlySession.RedeemPath}?token={Uri.EscapeDataString(token)}{(next is null ? "" : "&next=" + Uri.EscapeDataString(next))}",
            UriKind.Relative);
    }

    private static HttpRequestMessage Request(LiveHubFixture site, string method, string path)
    {
        var request = site.Post(path, "{}");
        request.Method = new HttpMethod(method);
        return request;
    }

    private static Task<(HttpStatusCode Status, JsonNode? Body)> TextAsync(LiveHubFixture site, HttpClient http,
        string query)
    {
        return site.GraphqlAsync(http, JsonSerializer.Serialize(new { query }));
    }

    private static string? Code(JsonNode? body)
    {
        return body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>();
    }

    private static string Persisted(string id)
    {
        return $"{{\"id\":\"{id}\",\"variables\":{{}}}}";
    }

    private static string Sha256(string text)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static Task SubscribeAsync(ClientWebSocket socket, string id, string query)
    {
        return SendAsync(socket,
            new JsonObject { ["id"] = id, ["type"] = "subscribe", ["payload"] = new JsonObject { ["query"] = query } });
    }

    private static async Task SendAsync(ClientWebSocket socket, JsonObject message)
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text, true, Ct);
    }

    /// <summary>The next message that is not a ping (answered).</summary>
    private static async Task<JsonNode> NextAsync(ClientWebSocket socket)
    {
        while (true)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Wait);
            var buffer = new byte[64 * 1024];
            using var text = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, timeout.Token);
                await text.WriteAsync(buffer.AsMemory(0, result.Count), timeout.Token);
            } while (!result.EndOfMessage);

            var message = JsonNode.Parse(text.ToArray()) ?? throw new InvalidOperationException("an empty message");
            if (!string.Equals(message["type"]?.GetValue<string>(), "ping", StringComparison.Ordinal))
                return message;
            await SendAsync(socket, new JsonObject { ["type"] = "pong" });
        }
    }
}
