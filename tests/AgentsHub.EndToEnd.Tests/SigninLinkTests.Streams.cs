using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Core.Graphql;
using AgentsHub.Site;
using AgentsHub.Storage;
using HotChocolate.AspNetCore.Subscriptions.Protocols;
using HotChocolate.Execution;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     Every subscription field over every transport ends with the session however it ends, and so does a response held
///     open with no stream format.
/// </summary>
public sealed partial class SigninLinkTests
{
    private const string Expiry = "expiry";
    private const string AgentSignOut = "the agent's sign-out";
    private const string OwnerSignOut = "the owner's sign-out";
    private const string StampRotation = "a rotation of the security stamp";

    private const string TransportWs = "graphql-transport-ws";
    private const string LegacyWs = "graphql-ws";
    private const string HeldOpen = "a plain POST held open";

    private const string HeldQuery = "query Held { heldOpen }";
    private const string SwitchKey = "1";

    private static readonly string[] Sockets = [TransportWs, LegacyWs];

    /// <summary>What a POST may ask to be answered in: the stream formats and the single-result ones.</summary>
    private static readonly string[] Accepts =
        ["text/event-stream", "multipart/mixed", "*/*", "application/graphql-response+json", "application/json"];

    private static readonly TimeSpan Verdict = TimeSpan.FromSeconds(5);

    /// <summary>With the payload field that grows per delivery; a field added without a document fails the test.</summary>
    private static readonly Dictionary<string, (string Document, string Value)> StreamDocuments =
        new(StringComparer.Ordinal)
        {
            ["changes"] = ("subscription Changes($after: Long!) { changes(afterSeq: $after) { seq } }", "seq"),
            ["directorySwitch"] = ("subscription Switch($id: ID!) { directorySwitch(id: $id) { step } }", "step")
        };

    /// <summary>A WebSocket by a persisted id, or by a document only in Development; every other cell is refused.</summary>
    private static bool Carries(string transport, bool persisted, string environment)
    {
        return Sockets.Contains(transport, StringComparer.Ordinal) && (persisted || string.Equals(environment, "Development", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Expiry, "Production")]
    [InlineData(AgentSignOut, "Production")]
    [InlineData(OwnerSignOut, "Production")]
    [InlineData(StampRotation, "Production")]
    [InlineData(Expiry, "Development")]
    [InlineData(AgentSignOut, "Development")]
    [InlineData(OwnerSignOut, "Development")]
    [InlineData(StampRotation, "Development")]
    public async Task ReadOnly_EveryStreamOverEveryTransport_EndsWithTheSession(string ending, string environment)
    {
        var root = Directory.CreateDirectory(Path.Combine(_tmp, "wwwroot")).FullName;
        await File.WriteAllTextAsync(Path.Combine(root, "index.html"), LiveHubFixture.IndexHtml, Ct);
        string[] operations =
            [LiveHubFixture.ViewerQuery, HeldQuery, .. StreamDocuments.Values.Select(s => s.Document)];
        await File.WriteAllTextAsync(Path.Combine(root, "persisted-operations.json"),
            JsonSerializer.Serialize(operations.ToDictionary(Sha256, o => o, StringComparer.Ordinal)), Ct);
        await using var site = await LiveHubFixture.StartAsync(environment: environment, webRoot: root,
            configure: b => b.Services.AddGraphQLServer().AddTypeExtension<HeldOpenQuery>());
        var ubt = await SeededAsync(site);
        using var owner = await SiteSession.SignInAsync(site);
        var (agent, cookies) = await ReadOnlyAsync(site, 10);
        using var disposeAgent = agent;
        var copied = site.Copy(cookies);
        using var copy = site.TcpClient(copied);
        // one HTTP request first (the security stamp check runs), then the streams
        site.Time.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(HttpStatusCode.OK,
            (await site.GraphqlAsync(copy, Persisted(LiveHubFixture.ViewerQueryId))).Status);

        var executor = await site.App.Services.GetRequiredService<IRequestExecutorProvider>()
            .GetExecutorAsync(cancellationToken: Ct);
        Assert.Equal(
            executor.Schema.SubscriptionType!.Fields.Where(f => !f.IsIntrospectionField).Select(f => f.Name)
                .Order(StringComparer.Ordinal),
            StreamDocuments.Keys.Order(StringComparer.Ordinal));

        // and the WebSocket protocols from the endpoint's handlers: one enabled later fails here until the matrix has its cells
        Assert.Equal(
            executor.Schema.Services.GetServices<IProtocolHandler>().Select(h => h.Name)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
            Sockets.Order(StringComparer.Ordinal));

        var floor = new Dictionary<string, long>(StringComparer.Ordinal)
        { ["changes"] = site.Scalar("SELECT max(Seq) FROM log_Change") + 1, ["directorySwitch"] = 1 };
        var cells = new List<Cell>();
        var problems = new List<string>();
        try
        {
            foreach (var field in StreamDocuments.Keys)
                foreach (var transport in (string[])[.. Sockets, .. Accepts])
                    foreach (var persisted in (bool[])[true, false])
                        cells.Add(await OpenAsync(site, copied, copy, field, transport, persisted));
            using var heldRequest = site.Post("/graphql",
                string.Equals(environment, "Development", StringComparison.Ordinal)
                    ? JsonSerializer.Serialize(new { query = HeldQuery })
                    : Persisted(Sha256(HeldQuery)));
            var held = copy.SendAsync(heldRequest, Ct);

            // the positive control: every cell the endpoint takes delivers before the end
            var step = await ControlAsync(site, ubt, cells, floor);
            problems.AddRange(cells.SelectMany(cell => CellProblems(cell, ending, environment)));
            Assert.False(held.IsCompleted, "the held query answered before the session ended: no positive control");
            await EndSessionAsync(ending, site, agent, owner);

            // nothing committed after the end is delivered, and no transport stays open
            var mark = new Dictionary<string, long>(StringComparer.Ordinal)
            { ["changes"] = site.Scalar("SELECT max(Seq) FROM log_Change"), ["directorySwitch"] = step };
            for (var i = 0; i < 2; i++)
                await DeliverAsync(site, ubt, ++step);
            var after = await Task.WhenAll(cells.Where(c => c.Delivered)
                .Select(async c => (c.Name, Problem: await AfterTheEndAsync(c, mark[c.Field]))));
            problems.AddRange(after.Where(a => a.Problem is not null).Select(a => $"{a.Name}: {a.Problem} ({ending})"));
            if (await Task.WhenAny(held, Task.Delay(Wait, Ct)) != held)
                problems.Add($"{HeldOpen}: still open after {ending}");
            else if (held.IsCompletedSuccessfully &&
                     (await (await held).Content.ReadAsStringAsync(Ct)).Contains("\"heldOpen\":true",
                         StringComparison.Ordinal))
                problems.Add($"{HeldOpen}: answered after {ending}");
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"{ending} / {environment} / {HeldOpen}: {(held.IsFaulted ? "cut" : held.Status.ToString())}");

            Assert.Equal(HttpStatusCode.Unauthorized,
                (await site.GraphqlAsync(agent, Persisted(LiveHubFixture.ViewerQueryId))).Status);
            foreach (var protocol in Sockets)
            {
                var (late, handshake) = await site.WebSocketAsync(copied, protocol: protocol);
                late?.Dispose();
                Assert.Equal(HttpStatusCode.Unauthorized, handshake);
            }

            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }
        finally
        {
            foreach (var cell in cells)
                cell.Dispose();
        }
    }

    /// <summary>What is wrong with one cell: it carries what it should not, or refuses what it should carry, or delivered though refused.</summary>
    private static IEnumerable<string> CellProblems(Cell cell, string ending, string environment)
    {
        var carries = Carries(cell.Transport, cell.ByPersistedId, environment);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{ending} / {environment} / {cell.Name}: {(cell.Delivered ? "delivers" : "refused - " + cell.Refused)}");
        if (cell.Delivered != carries)
            yield return
                $"{cell.Name}: {(cell.Delivered ? "the endpoint carries it" : "refused - " + cell.Refused)}, expected {(carries ? "a stream" : "a refusal")}";
        if (!cell.Delivered && cell.Max > -1)
            yield return $"{cell.Name}: refused, yet it delivered {cell.Seen}";
    }

    private static async Task EndSessionAsync(string ending, LiveHubFixture site, HttpClient agent, SiteSession owner)
    {
        switch (ending)
        {
            case Expiry:
                site.Time.Advance(TimeSpan.FromMinutes(2));
                break;
            case AgentSignOut:
                using (var signOut = site.Post("/auth/signout", "{}"))
                {
                    Assert.Equal(HttpStatusCode.NoContent, (await agent.SendAsync(signOut, Ct)).StatusCode);
                }

                break;
            case OwnerSignOut:
                using (var signOut = site.Post("/auth/signout", "{}"))
                {
                    Assert.Equal(HttpStatusCode.NoContent, (await owner.Http.SendAsync(signOut, Ct)).StatusCode);
                }

                break;
            default:
                var service = site.App.Services.GetRequiredService<ISiteService>();
                var user = await service.UserAsync(Ct) ?? throw new InvalidOperationException("no site user");
                user.SecurityStamp = Guid.NewGuid().ToString("N");
                await service.UpdateUserAsync(user, ChangeContext.Owner, Ct);
                break;
        }
    }

    // the streams end themselves, the owner's too: each ends with SESSION_ENDED at sign-out and at ticket expiry
    [Theory]
    [InlineData(OwnerSignOut)]
    [InlineData(Expiry)]
    public async Task EverySubscriptionOfTheSchema_EndsItself_WithSessionEnded(string ending)
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var ubt = await SeededAsync(dev);
        using var owner = await SiteSession.SignInAsync(dev);
        var executor = await dev.App.Services.GetRequiredService<IRequestExecutorProvider>()
            .GetExecutorAsync(cancellationToken: Ct);
        Assert.Equal(
            executor.Schema.SubscriptionType!.Fields.Where(f => !f.IsIntrospectionField).Select(f => f.Name)
                .Order(StringComparer.Ordinal),
            StreamDocuments.Keys.Order(StringComparer.Ordinal));
        var floor = new Dictionary<string, long>(StringComparer.Ordinal)
        { ["changes"] = dev.Scalar("SELECT max(Seq) FROM log_Change") + 1, ["directorySwitch"] = 1 };
        var cells = new List<Cell>();
        try
        {
            foreach (var field in StreamDocuments.Keys)
                cells.Add(await OpenAsync(dev, owner.Cookies, owner.Http, field, TransportWs, false));
            await ControlAsync(dev, ubt, cells, floor);
            Assert.All(cells, c => Assert.True(c.Delivered, $"{c.Name}: {c.Refused}"));

            if (string.Equals(ending, Expiry, StringComparison.Ordinal))
                dev.Time.Advance(TimeSpan.FromHours(12) + TimeSpan.FromSeconds(1));
            else
                using (var signOut = dev.Post("/auth/signout", "{}"))
                {
                    Assert.Equal(HttpStatusCode.NoContent, (await owner.Http.SendAsync(signOut, Ct)).StatusCode);
                }

            foreach (var cell in cells)
                while (!cell.Seen.Contains(StreamSession.EndedCode, StringComparison.Ordinal))
                    Assert.True(await cell.ReadNextAsync(Verdict) == Read.Text,
                        $"{cell.Name}: no {StreamSession.EndedCode} after {ending}: {Excerpt(cell.Seen)}");
        }
        finally
        {
            foreach (var cell in cells)
                cell.Dispose();
        }
    }

    // the gate's own expiry, with no subscription behind the request: a POST that only waits is cut at the session's end
    [Fact]
    public async Task ReadOnly_APostHeldOpenWithNoStream_IsCutAtTheSessionsExpiry()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development",
            configure: b => b.Services.AddGraphQLServer().AddTypeExtension<HeldOpenQuery>());
        var (agent, cookies) = await ReadOnlyAsync(dev, 10);
        using var disposeAgent = agent;
        dev.Time.Advance(TimeSpan.FromMinutes(9));
        var before = HeldRequests.Entered;
        var held = HeldAsync(dev.TcpClient(dev.Copy(cookies)),
            dev.Post("/graphql", JsonSerializer.Serialize(new { query = HeldQuery })));
        // the positive control, a minute before the end: the request is inside the query, and waits
        await Poll.UntilAsync(() => HeldRequests.Entered != before, "the held query to start", Wait, Ct);

        Assert.False(held.IsCompleted, "the held query answered before the session ended: no positive control");

        dev.Time.Advance(TimeSpan.FromMinutes(2));

        Assert.True(await Task.WhenAny(held, Task.Delay(Wait, Ct)) == held,
            "the held POST outlived the session's end");
        var answer = await held;
        Assert.Null(answer);
    }

    // so is a socket that only said connection_init
    [Fact]
    public async Task ReadOnly_AnIdleSocketWithNoStream_IsCutAtTheSessionsExpiry()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var (agent, cookies) = await ReadOnlyAsync(dev, 10);
        agent.Dispose();
        var (socket, handshake) = await dev.WebSocketAsync(cookies);
        Assert.True(socket is not null, $"handshake {handshake}");
        using var idle = new Cell("changes", TransportWs, false, "seq");
        idle.Use(socket);
        await SendAsync(socket, new JsonObject { ["type"] = "connection_init", ["payload"] = new JsonObject() });
        while (!idle.Seen.Contains("connection_ack", StringComparison.Ordinal))
            Assert.Equal(Read.Text, await idle.ReadNextAsync(Wait));

        // the positive control, a minute before the end: the socket answers
        dev.Time.Advance(TimeSpan.FromMinutes(9));
        await SendAsync(socket, new JsonObject { ["type"] = "ping" });
        while (!idle.Seen.Contains("pong", StringComparison.Ordinal))
            Assert.Equal(Read.Text, await idle.ReadNextAsync(Wait));

        dev.Time.Advance(TimeSpan.FromMinutes(2));

        Assert.True(await EndsAsync(idle), "the idle socket outlived the session's end");
    }

    /// <summary>Sends the held query, and disposes its client and request when the answer - or the cut - came.</summary>
    /// <returns>The answer's body; null when the hub cut the request.</returns>
    private static async Task<string?> HeldAsync(HttpClient http, HttpRequestMessage request)
    {
        try
        {
            using var response = await http.SendAsync(request, Ct);
            return await response.Content.ReadAsStringAsync(Ct);
        }
        catch (HttpRequestException)
        {
            return null; // the connection was aborted under the request
        }
        finally
        {
            request.Dispose();
            http.Dispose();
        }
    }

    /// <summary>True when the cell's transport ended within <see cref="Verdict" />, whatever it still said on the way.</summary>
    private static async Task<bool> EndsAsync(Cell cell)
    {
        var started = Stopwatch.GetTimestamp();
        while (Verdict - Stopwatch.GetElapsedTime(started) is var left && left > TimeSpan.Zero)
        {
            var read = await cell.ReadNextAsync(left);
            if (read != Read.Text)
                return read == Read.Ended;
        }

        return false;
    }

    // one function ends a session, every way a session ends runs it, and a cut runs once, never for what closed first
    [Fact]
    public async Task Sessions_EveryEndingCutsWhatTheSessionHolds_Once()
    {
        var sessions = hub.App.Services.GetRequiredService<SiteSessions>();
        var cuts = new List<string>();

        SessionHold Hold(string session, string name, object? owner = null)
        {
            return sessions.Hold(session, () => cuts.Add(name), owner);
        }

        // the expiry, on the hub's clock: everything the session holds, armed or not; another session is untouched
        using var a1 = Hold("agent-a", "a1");
        using var a2 = Hold("agent-a", "a2");
        using var b1 = Hold("agent-b", "b1");
        a1.EndAt(hub.Time.GetUtcNow() + TimeSpan.FromMinutes(10));
        hub.Time.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromMilliseconds(1));
        Assert.Empty(cuts);
        hub.Time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(["a1", "a2"], cuts.Order(StringComparer.Ordinal), StringComparer.Ordinal);

        // the session's sign-out: its own request is left to answer; what was cut is not cut again
        cuts.Clear();
        var request = new object();
        using var b2 = Hold("agent-b", "b2", request);
        sessions.End("agent-b", request);
        sessions.End("agent-a");
        Assert.Equal(["b1"], cuts);

        // the owner's sign-out: every session - but nothing that closed first
        cuts.Clear();
        Hold("agent-c", "closed").Dispose();
        using var c1 = Hold("agent-c", "c1");
        sessions.EndAll();
        Assert.Equal(["b2", "c1"], cuts.Order(StringComparer.Ordinal), StringComparer.Ordinal);

        // any rotation of the security stamp, at its one writer; a write that keeps the stamp ends nothing
        cuts.Clear();
        using var d1 = Hold("agent-d", "d1");
        var service = hub.App.Services.GetRequiredService<ISiteService>();
        await service.EnsureUserAsync(ChangeContext.Owner, Ct);
        var user = await service.UserAsync(Ct) ?? throw new InvalidOperationException("no site user");
        await service.UpdateUserAsync(user, ChangeContext.Owner, Ct);
        Assert.Empty(cuts);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await service.UpdateUserAsync(user, ChangeContext.Owner, Ct);
        Assert.Equal(["d1"], cuts);
    }

    // a handshake racing the sign-out keeps no socket: a request is registered before the session is looked up
    [Fact]
    public async Task ReadOnly_HandshakesRacingTheSignOut_NoSocketOutlivesIt()
    {
        await using var site = await LiveHubFixture.StartAsync();
        var (agent, cookies) = await ReadOnlyAsync(site);
        using var disposeAgent = agent;
        var copied = site.Copy(cookies);
        using var signOut = site.Post("/auth/signout", "{}");
        var racing = Enumerable.Range(0, 24).Select(_ => site.WebSocketAsync(copied)).ToList();
        var signedOut = agent.SendAsync(signOut, Ct);
        racing.AddRange(Enumerable.Range(0, 24).Select(_ => site.WebSocketAsync(copied)));
        Assert.Equal(HttpStatusCode.NoContent, (await signedOut).StatusCode);
        var cells = new List<Cell>();
        try
        {
            foreach (var (socket, status) in await Task.WhenAll(racing))
            {
                if (socket is null)
                {
                    // refused at the door, or aborted on the way in: the sign-out landed after the handshake was registered
                    Assert.True(status == HttpStatusCode.Unauthorized || (int)status == 0, $"a handshake answered {(int)status}");
                    continue;
                }

                var cell = new Cell("changes", TransportWs, true, "seq");
                cell.Use(socket);
                cells.Add(cell);
            }

            // no connection_init is sent: a socket the hub left open stays silent well past the verdict
            var reads = await Task.WhenAll(cells.Select(c => c.ReadNextAsync(Verdict)));
            Assert.All(reads, read => Assert.Equal(Read.Ended, read));
        }
        finally
        {
            foreach (var cell in cells)
                cell.Dispose();
        }
    }
}
