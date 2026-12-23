using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using AgentsHub.Core.Graphql;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using HotChocolate.Subscriptions;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The cells of the stream matrix.</summary>
public sealed partial class SigninLinkTests
{
    /// <summary>The positive control of every cell at once: delivers until each one delivered or was refused.</summary>
    /// <returns>The last step sent.</returns>
    private static async Task<int> ControlAsync(LiveHubFixture site, IUbtService ubt, IReadOnlyList<Cell> cells,
        Dictionary<string, long> floor)
    {
        var step = 0;
        using var pumping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var pump = PumpAsync(site, ubt, () => ++step, pumping.Token);
        await Task.WhenAll(cells.Select(c => ControlCellAsync(c, floor[c.Field])));
        await pumping.CancelAsync();
        await pump;
        return step;
    }

    /// <summary>Makes every subscription field deliver once.</summary>
    private static async Task DeliverAsync(LiveHubFixture site, IUbtService ubt, int step)
    {
        await ubt.CreateTaskAsync(new NewTask("DM", $"delivery {step}"), ChangeContext.Owner, Ct);
        await site.App.Services.GetRequiredService<ITopicEventSender>()
            .SendAsync(SwitchProgress.Topic(SwitchKey),
                new SwitchStep(SwitchKey, step, int.MaxValue, "test", false, null), Ct);
    }

    /// <summary>
    ///     Delivers again after every subscription the hub takes: a step sent before a subscription is in its topic's list is
    ///     lost (<see cref="OneAtATimeReceiver.Subscribed" />).
    /// </summary>
    private static async Task PumpAsync(LiveHubFixture site, IUbtService ubt, Func<int> next, CancellationToken stop)
    {
        var receiver = (OneAtATimeReceiver)site.App.Services.GetRequiredService<ITopicEventReceiver>();
        // a channel, not a semaphore: a subscription racing the unhook may still signal, and a channel needs no dispose
        var taken = Channel.CreateUnbounded<bool>();
        void OnSubscribed() => taken.Writer.TryWrite(true);
        receiver.Subscribed += OnSubscribed;
        try
        {
            // the subscriptions taken before the hook above get this delivery, every later one its own
            await DeliverAsync(site, ubt, next());
            while (true)
            {
                try
                {
                    await taken.Reader.ReadAsync(stop);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    return;
                }

                await DeliverAsync(site, ubt, next());
            }
        }
        finally
        {
            receiver.Subscribed -= OnSubscribed;
        }
    }

    private static JsonObject Variables(LiveHubFixture site, string field)
    {
        return string.Equals(field, "changes", StringComparison.Ordinal)
            ? new JsonObject { ["after"] = site.Scalar("SELECT max(Seq) FROM log_Change") }
            : new JsonObject
            { ["id"] = Convert.ToBase64String(Encoding.UTF8.GetBytes($"MemoryDirectory:{SwitchKey}")) };
    }

    /// <summary>A cell refused at the door says why; any other is decided by <see cref="ControlCellAsync" />.</summary>
    private static async Task<Cell> OpenAsync(LiveHubFixture site, CookieContainer cookies, HttpClient http,
        string field, string transport, bool persisted)
    {
        var (document, value) = StreamDocuments[field];
        var variables = Variables(site, field);
        var cell = new Cell(field, transport, persisted, value);
        if (Sockets.Contains(transport, StringComparer.Ordinal))
        {
            var payload = persisted
                ? new JsonObject { ["id"] = Sha256(document), ["query"] = "", ["variables"] = variables }
                : new JsonObject { ["query"] = document, ["variables"] = variables };
            await SubscribeAsync(site, cookies, cell, payload);
            return cell;
        }

        var request = site.Post("/graphql", (persisted
            ? new JsonObject { ["id"] = Sha256(document), ["variables"] = variables }
            : new JsonObject { ["query"] = document, ["variables"] = variables }).ToJsonString());
        cell.Own(request);
        request.Headers.Accept.ParseAdd(transport);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Ct);
        cell.Own(response);
        var media = response.Content.Headers.ContentType?.MediaType;
        if (response.StatusCode == HttpStatusCode.OK && media is "text/event-stream" or "multipart/mixed")
        {
            cell.Use(await response.Content.ReadAsStreamAsync(Ct));
            return cell;
        }

        var body = await response.Content.ReadAsStringAsync(Ct).WaitAsync(Wait, Ct);
        cell.Saw(body);
        cell.Refused = $"{(int)response.StatusCode} {media} {Excerpt(body)}";
        return cell;
    }

    /// <summary>A refusal on the way says why.</summary>
    private static async Task SubscribeAsync(LiveHubFixture site, CookieContainer cookies, Cell cell, JsonObject payload)
    {
        var (socket, handshake) = await site.WebSocketAsync(cookies, protocol: cell.Transport);
        if (socket is null)
        {
            cell.Refused = $"handshake {(int)handshake}";
            return;
        }

        cell.Use(socket);
        await SendAsync(socket, new JsonObject { ["type"] = "connection_init", ["payload"] = new JsonObject() });
        while (!cell.Seen.Contains("connection_ack", StringComparison.Ordinal))
            if (await cell.ReadNextAsync(Wait) != Read.Text)
            {
                cell.Refused = "no connection_ack";
                return;
            }

        var subscribe = string.Equals(cell.Transport, TransportWs, StringComparison.Ordinal) ? "subscribe" : "start";
        await SendAsync(socket, new JsonObject { ["id"] = "1", ["type"] = subscribe, ["payload"] = payload });
    }

    /// <summary>It delivers a value from <paramref name="floor" /> on, or the endpoint refused it.</summary>
    private static async Task ControlCellAsync(Cell cell, long floor)
    {
        if (cell.Refused is not null)
            return;
        while (cell.Max < floor)
        {
            if (cell.Failed)
            {
                cell.Refused = Excerpt(cell.Seen);
                return;
            }

            if (await cell.ReadNextAsync(Wait) != Read.Text)
            {
                cell.Refused = cell.Failed ? Excerpt(cell.Seen) : $"no delivery: {Excerpt(cell.Seen)}";
                return;
            }
        }

        cell.Delivered = true;
    }

    /// <summary>Null when the transport ended with nothing newer than <paramref name="mark" /> delivered.</summary>
    private static async Task<string?> AfterTheEndAsync(Cell cell, long mark)
    {
        while (true)
        {
            var read = await cell.ReadNextAsync(Verdict);
            if (cell.Max > mark)
                return $"delivered {cell.Max} after the end (the last before it: {mark})";
            if (read == Read.Ended)
                return null;
            if (read == Read.Silent)
                return "the transport stayed open after the end";
        }
    }

    private static string Excerpt(string text)
    {
        return text.Length <= 160 ? text.ReplaceLineEndings(" ") : text[..160].ReplaceLineEndings(" ");
    }

    private enum Read
    {
        Text,
        Ended,
        Silent
    }

    private sealed class Cell(string field, string transport, bool persisted, string value) : IDisposable
    {
        private readonly List<IDisposable> _owned = [];
        private readonly StringBuilder _seen = new();
        private readonly Regex _value = new($"\"{Regex.Escape(value)}\"\\s*:\\s*(\\d+)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        private Stream? _body;
        private ClientWebSocket? _socket;

        public string Field { get; } = field;

        public string Transport { get; } = transport;

        public bool ByPersistedId { get; } = persisted;

        public string Name => $"{Field} over {Transport} by {(ByPersistedId ? "a persisted id" : "a plain document")}";

        /// <summary>Why the endpoint did not carry the stream; null while it may.</summary>
        public string? Refused { get; set; }

        /// <summary>The stream delivered before the end.</summary>
        public bool Delivered { get; set; }

        /// <summary>The transport answered with an error instead of a result.</summary>
        public bool Failed { get; private set; }

        public string Seen => _seen.ToString();

        /// <summary>The highest value delivered so far; -1 for none.</summary>
        public long Max => _value.Matches(Seen).Select(m => long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            .DefaultIfEmpty(-1).Max();

        public void Dispose()
        {
            foreach (var owned in _owned)
                owned.Dispose();
        }

        public void Own(IDisposable owned)
        {
            _owned.Add(owned);
        }

        public void Use(ClientWebSocket socket)
        {
            _socket = socket;
            _owned.Add(socket);
        }

        public void Use(Stream body)
        {
            _body = body;
            _owned.Add(body);
        }

        public void Saw(string text)
        {
            _seen.Append(text);
            Failed |= text.Contains("\"errors\"", StringComparison.Ordinal);
        }

        /// <summary>Text came, the transport ended, or nothing came within <paramref name="wait" />.</summary>
        public async Task<Read> ReadNextAsync(TimeSpan wait)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(wait);
            var buffer = new byte[16 * 1024];
            try
            {
                if (_socket is { } socket)
                    return await ReadSocketAsync(socket, buffer, timeout.Token);

                if (_body is { } body)
                {
                    var count = await body.ReadAsync(buffer, timeout.Token);
                    if (count == 0)
                        return Read.Ended;
                    Saw(Encoding.UTF8.GetString(buffer, 0, count));
                    return Read.Text;
                }

                return Read.Ended;
            }
            catch (Exception ex) when (ex is WebSocketException or IOException or HttpRequestException)
            {
                return Read.Ended;
            }
            catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
            {
                return Read.Silent;
            }
        }

        /// <summary>A ping is answered, a keep-alive dropped.</summary>
        private async Task<Read> ReadSocketAsync(ClientWebSocket socket, byte[] buffer, CancellationToken ct)
        {
            using var text = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                    return Read.Ended;
                await text.WriteAsync(buffer.AsMemory(0, result.Count), ct);
            } while (!result.EndOfMessage);

            var message = Encoding.UTF8.GetString(text.ToArray());
            var type = JsonNode.Parse(message)?["type"]?.GetValue<string>();
            if (string.Equals(type, "ping", StringComparison.Ordinal))
                await SendAsync(socket, new JsonObject { ["type"] = "pong" });
            else if (!string.Equals(type, "ka", StringComparison.Ordinal))
                _seen.Append(message).Append('\n');
            Failed |= type is "error" or "connection_error";
            return Read.Text;
        }
    }
}
