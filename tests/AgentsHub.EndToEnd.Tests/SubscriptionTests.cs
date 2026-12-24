using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Core.Graphql;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using HotChocolate.Execution;
using HotChocolate.Subscriptions;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The change feed over the site's WebSocket: resumes from a Seq, subscriptions only, signed in only.</summary>
public sealed class SubscriptionTests(LiveHubFixture hub) : IClassFixture<LiveHubFixture>
{
    private const string SessionEnded = ChangeSubscription.SessionEndedCode;
    private static readonly TimeSpan Wait = TestTimeouts.Hang;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // HotChocolate's topic can lose one of two subscriptions started at once (never delivers): the hub lets one in at a time
    [Fact]
    public async Task Subscriptions_EnterTheTopicReceiver_OneAtATime()
    {
        var receiver = new HeldReceiver();
        using var hubs = new OneAtATimeReceiver(receiver);
        var first = EnterAsync();
        await receiver.FirstEntered;
        // a call runs on the caller's thread up to its first wait: unless the hub holds it back, the second is inside the receiver
        // when this returns
        var second = EnterAsync();
        Assert.Equal(1, receiver.Most);

        receiver.Release();
        await Task.WhenAll(first, second);
        Assert.Equal(2, receiver.Entered);
        Assert.Equal(1, receiver.Most);

        async Task<ISourceStream<long>> EnterAsync()
        {
            return await hubs.SubscribeAsync<long>("topic", Ct);
        }
    }

    // every resolver gets the receiver that lets one subscription in at a time
    [Fact]
    public void TheHubsTopicReceiver_IsTheOneAtATimeReceiver()
    {
        Assert.IsType<OneAtATimeReceiver>(hub.App.Services.GetRequiredService<ITopicEventReceiver>());
    }

    [Fact]
    public async Task Subscription_ResumeFromSeq_DeliversGap()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var ubt = await SeededAsync(dev);
        var cookies = await SignedInAsync(dev);
        var from = dev.Scalar("SELECT max(Seq) FROM log_Change");
        for (var i = 1; i <= 3; i++)
            await ubt.CreateTaskAsync(new NewTask("DM", $"gap {i}"), ChangeContext.Owner, Ct);
        var gap = Seqs(dev, from);

        using var socket = await OpenAsync(dev, cookies);
        await StartSubscriptionAsync(socket, $"subscription {{ changes(afterSeq: {from}) {{ seq entity truncated }} }}");
        // three writes, each with its log rows (a task write can log more than one)
        Assert.True(gap.Count >= 3);
        var received = new List<long>();
        while (received.Count < gap.Count)
            received.Add(Seq(await NextAsync(socket)));
        Assert.Equal(gap, received);

        var before = dev.Scalar("SELECT max(Seq) FROM log_Change");
        await ubt.CreateTaskAsync(new NewTask("DM", "live"), ChangeContext.Owner, Ct);
        Assert.Equal(before + 1, Seq(await NextAsync(socket)));
    }

    // production: Relay's persisted id, the empty query graphql-ws 6 must send with it
    [Fact]
    public async Task Subscription_PersistedId_EmptyQuery_Runs()
    {
        var cookies = await SignedInAsync(hub);
        var from = hub.Scalar("SELECT max(Seq) FROM log_Change");
        using var socket = await OpenAsync(hub, cookies);
        await SendAsync(socket, new JsonObject
        {
            ["id"] = "1", ["type"] = "subscribe",
            ["payload"] = new JsonObject
            {
                ["id"] = LiveHubFixture.ChangesSubscriptionId, ["query"] = "",
                ["variables"] = new JsonObject { ["after"] = from }
            }
        });
        await SeededAsync(hub,
            string.Concat(Guid.NewGuid().ToString("N").Where(char.IsLetter).Take(5)).ToUpperInvariant()
                .PadRight(5, 'X'));
        var message = await NextAsync(socket);
        Assert.True(Seq(message) > from, message.ToJsonString());
    }

    [Fact]
    public async Task Subscription_WithoutCookie_Refused()
    {
        var (socket, status) = await hub.WebSocketAsync(null);
        Assert.Null(socket);
        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task Subscription_ForeignOrigin_Refused()
    {
        var cookies = await SignedInAsync(hub);
        var (socket, status) = await hub.WebSocketAsync(cookies, "http://localhost:5173");
        Assert.Null(socket);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        // positive control: the site's own origin opens
        var (own, ok) = await hub.WebSocketAsync(cookies);
        using (own)
        {
            Assert.Equal(HttpStatusCode.SwitchingProtocols, ok);
        }
    }

    [Fact]
    public async Task Mutation_OverWebSocket_Refused()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var ubt = await SeededAsync(dev);
        var task = await ubt.CreateTaskAsync(new NewTask("DM", "the title"), ChangeContext.Owner, Ct);
        var cookies = await SignedInAsync(dev);
        using var http = dev.TcpClient(cookies);
        var id = (await dev.GraphqlAsync(http,
                $"{{\"query\":\"{{ task(displayId: \\\"{task.DisplayId}\\\") {{ id }} }}\"}}"))
            .Body?["data"]?["task"]?["id"]?.GetValue<string>();
        using var socket = await OpenAsync(dev, cookies);

        await StartSubscriptionAsync(socket,
            $"mutation {{ updateTask(id: \"{id}\", revision: {task.Revision}, patch: {{ title: \"over the socket\" }}) {{ title }} }}");
        var refused = await NextAsync(socket);
        Assert.True(string.Equals(refused["type"]?.GetValue<string>(), "error", StringComparison.Ordinal) || refused["payload"]?["errors"] is not null,
            refused.ToJsonString());
        Assert.Equal("the title",
            (await ubt.GetTaskAsync(TaskRef.Parse(task.DisplayId), Ct)).Title); // the write never ran

        await SendAsync(socket,
            new JsonObject
            {
                ["id"] = "2", ["type"] = "subscribe", ["payload"] = new JsonObject { ["query"] = "{ viewer { name } }" }
            });
        var query = await NextAsync(socket);
        Assert.DoesNotContain("owner", query.ToJsonString(), StringComparison.Ordinal);

        // positive control: the same mutation over POST runs
        var (status, body) = await dev.GraphqlAsync(http,
            $"{{\"query\":\"mutation {{ updateTask(id: \\\"{id}\\\", revision: {task.Revision}, patch: {{ title: \\\"over POST\\\" }}) {{ title }} }}\"}}");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("over POST", body?["data"]?["updateTask"]?["title"]?.GetValue<string>());
    }

    // a sign-out ends every open stream; the copied cookie's reconnect is refused once the stamp check runs
    [Fact]
    public async Task Subscription_EndsAtSignOut_ReconnectRefused()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var cookies = await SignedInAsync(dev);
        var copy = dev.Copy(cookies);
        using var socket = await OpenAsync(dev, cookies);
        await StartSubscriptionAsync(socket,
            $"subscription {{ changes(afterSeq: {dev.Scalar("SELECT max(Seq) FROM log_Change")}) {{ seq }} }}");

        using var http = dev.TcpClient(cookies);
        using var signOut = dev.Post("/auth/signout", "{}");
        Assert.Equal(HttpStatusCode.NoContent, (await http.SendAsync(signOut, Ct)).StatusCode);

        // the sign-out's own write (the rotated stamp) may arrive first; then the stream ends with the session's error
        Assert.Equal(SessionEnded, ErrorCode(await AfterChangesAsync(socket)));
        dev.Time.Advance(SiteHosting.StampCheck + TimeSpan.FromSeconds(1));
        var (again, status) = await dev.WebSocketAsync(copy);
        again?.Dispose();
        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    // the stream ends with the ticket; the reconnect with the expired cookie is 401
    [Fact]
    public async Task Subscription_EndsAtTicketExpiry_ReconnectRefused()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var ubt = await SeededAsync(dev);
        var cookies = await SignedInAsync(dev);
        var from = dev.Scalar("SELECT max(Seq) FROM log_Change");
        using var socket = await OpenAsync(dev, cookies);
        await StartSubscriptionAsync(socket, $"subscription {{ changes(afterSeq: {from}) {{ seq }} }}");
        await ubt.CreateTaskAsync(new NewTask("DM", "live"), ChangeContext.Owner, Ct);
        Assert.True(Seq(await NextAsync(socket)) > from); // live before the expiry

        dev.Time.Advance(TimeSpan.FromHours(12) + TimeSpan.FromSeconds(1));

        Assert.Equal(SessionEnded, ErrorCode(await AfterChangesAsync(socket)));
        var (again, status) = await dev.WebSocketAsync(cookies);
        again?.Dispose();
        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    // HTTP slides the cookie, the stream keeps its handshake's ticket: SESSION_ENDED while HTTP still signs in, so the site
    // confirms it over HTTP before it shows "Signed out"
    [Fact]
    public async Task Subscription_EndsAtHandshakeTicketExpiry_WhileSlidCookieStillSignedIn()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var cookies = await SignedInAsync(dev);
        using var socket = await OpenAsync(dev, cookies);
        await StartSubscriptionAsync(socket,
            $"subscription {{ changes(afterSeq: {dev.Scalar("SELECT max(Seq) FROM log_Change")}) {{ seq }} }}");
        using var http = dev.TcpClient(cookies);
        const string status = "{\"query\":\"{ hubStatus { lastSeq } }\"}";

        dev.Time.Advance(TimeSpan.FromHours(7)); // past half of the 12 h: this request slides the cookie
        Assert.Equal(HttpStatusCode.OK, (await dev.GraphqlAsync(http, status)).Status);
        dev.Time.Advance(TimeSpan.FromHours(5) + TimeSpan.FromSeconds(1));

        Assert.Equal(SessionEnded, ErrorCode(await AfterChangesAsync(socket)));
        Assert.Equal(HttpStatusCode.OK, (await dev.GraphqlAsync(http, status)).Status);
        var (again, handshake) = await dev.WebSocketAsync(cookies);
        again?.Dispose();
        Assert.Equal(HttpStatusCode.SwitchingProtocols, handshake); // a new socket with the slid cookie is signed in
    }

    [Fact]
    public async Task Subscription_OverCap_Truncated()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var ubt = await SeededAsync(dev);
        var cookies = await SignedInAsync(dev);
        var from = dev.Scalar("SELECT max(Seq) FROM log_Change");
        for (var i = 1; i <= 201; i++)
            await ubt.CreateTaskAsync(new NewTask("DM", $"bulk {i}"), ChangeContext.Owner, Ct);

        using var socket = await OpenAsync(dev, cookies);
        await StartSubscriptionAsync(socket, $"subscription {{ changes(afterSeq: {from}) {{ seq truncated }} }}");
        var gap = Seqs(dev, from);
        for (var i = 0; i < 200; i++)
        {
            var change = Change(await NextAsync(socket));
            Assert.Equal(gap[i], change?["seq"]?.GetValue<long>());
            Assert.False(change?["truncated"]?.GetValue<bool>());
        }

        Assert.True(Change(await NextAsync(socket))?["truncated"]?.GetValue<bool>());
    }

    private static async Task<IUbtService> SeededAsync(LiveHubFixture site, string key = "DM")
    {
        var ubt = site.App.Services.GetRequiredService<IUbtService>();
        await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, key, "Demo"),
            ChangeContext.Owner, Ct);
        return ubt;
    }

    private static async Task<CookieContainer> SignedInAsync(LiveHubFixture site)
    {
        var cookies = new CookieContainer();
        using var http = site.TcpClient(cookies);
        using var passkey = new SoftPasskey();
        Assert.Equal(HttpStatusCode.NoContent, await site.EnrollAsync(http, passkey));
        return cookies;
    }

    private static async Task<ClientWebSocket> OpenAsync(LiveHubFixture site, CookieContainer cookies)
    {
        var (socket, status) = await site.WebSocketAsync(cookies);
        Assert.True(socket is not null, $"handshake {status}");
        await SendAsync(socket, new JsonObject { ["type"] = "connection_init", ["payload"] = new JsonObject() });
        Assert.Equal("connection_ack", (await ReceiveAsync(socket))["type"]?.GetValue<string>());
        return socket;
    }

    private static Task StartSubscriptionAsync(ClientWebSocket socket, string query)
    {
        return SendAsync(socket,
            new JsonObject
            { ["id"] = "1", ["type"] = "subscribe", ["payload"] = new JsonObject { ["query"] = query } });
    }

    private static async Task SendAsync(ClientWebSocket socket, JsonObject message)
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text,
            true, Ct);
    }

    private static async Task<JsonNode> NextAsync(ClientWebSocket socket)
    {
        while (true)
        {
            var message = await ReceiveAsync(socket);
            if (!string.Equals(message["type"]?.GetValue<string>(), "ping", StringComparison.Ordinal))
                return message;
            await SendAsync(socket, new JsonObject { ["type"] = "pong" });
        }
    }

    private static async Task<JsonNode> ReceiveAsync(ClientWebSocket socket)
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

        return JsonNode.Parse(text.ToArray()) ?? throw new InvalidOperationException("an empty message");
    }

    private static JsonNode? Change(JsonNode message)
    {
        return message["payload"]?["data"]?["changes"];
    }

    /// <summary>The whole message when it carries no code.</summary>
    private static string? ErrorCode(JsonNode message)
    {
        return message["payload"]?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>() ?? message.ToJsonString();
    }

    /// <summary>The first message that is not a change (an error, or the end).</summary>
    private static async Task<JsonNode> AfterChangesAsync(ClientWebSocket socket)
    {
        while (true)
        {
            var message = await NextAsync(socket);
            if (!string.Equals(message["type"]?.GetValue<string>(), "next", StringComparison.Ordinal) || message["payload"]?["errors"] is not null)
                return message;
        }
    }

    private static long Seq(JsonNode message)
    {
        return Change(message)?["seq"]?.GetValue<long>() ?? throw new InvalidOperationException(message.ToJsonString());
    }

    private static List<long> Seqs(LiveHubFixture site, long after)
    {
        var seqs = new List<long>();
        var max = site.Scalar("SELECT max(Seq) FROM log_Change");
        for (var s = after + 1; s <= max; s++)
            if (site.Scalar("SELECT count(*) FROM log_Change WHERE Seq = $s", ("$s", s)) == 1)
                seqs.Add(s);
        return seqs;
    }

    /// <summary>Keeps every subscription inside until <see cref="Release" /> and counts how many are inside.</summary>
    private sealed class HeldReceiver : ITopicEventReceiver
    {
        private readonly TaskCompletionSource _firstEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _inside;

        public Task FirstEntered => _firstEntered.Task.WaitAsync(Wait, Ct);

        public int Entered { get; private set; }

        public int Most { get; private set; }

        public ValueTask<ISourceStream<TMessage>> SubscribeAsync<TMessage>(string topicName,
            CancellationToken cancellationToken = default)
        {
            return SubscribeAsync<TMessage>(topicName, null, null, cancellationToken);
        }

        public async ValueTask<ISourceStream<TMessage>> SubscribeAsync<TMessage>(string topicName, int? bufferCapacity,
            TopicBufferFullMode? bufferFullMode, CancellationToken cancellationToken = default)
        {
            lock (_released)
            {
                Entered++;
                Most = Math.Max(Most, ++_inside);
            }

            _firstEntered.TrySetResult();
            await _released.Task.WaitAsync(cancellationToken);
            lock (_released)
            {
                _inside--;
            }

            return new NoEvents<TMessage>();
        }

        public void Release()
        {
            _released.TrySetResult();
        }
    }

    private sealed class NoEvents<T> : ISourceStream<T>
    {
        public IAsyncEnumerable<T> ReadEventsAsync()
        {
            return AsyncEnumerable.Empty<T>();
        }

        IAsyncEnumerable<object?> ISourceStream.ReadEventsAsync()
        {
            return AsyncEnumerable.Empty<object?>();
        }

        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }
}
