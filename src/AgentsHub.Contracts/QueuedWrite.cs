using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Google.Protobuf;

namespace AgentsHub.Contracts;

/// <summary>
///     One line of the offline queue: a write the CLI could not deliver, replayed by the hub with <see cref="Key" /> as
///     its idempotency key. The line is <c>{"key","at","rpc","envelope","payload","placeholder"}</c>; <c>envelope</c> and
///     <c>payload</c> are proto JSON, the payload without its envelope and the envelope without its key.
/// </summary>
/// <param name="Rpc">The hub rpc that takes <paramref name="Payload" />, e.g. <c>Add</c> or <c>FactAdd</c>.</param>
/// <param name="Placeholder">On an <c>Add</c>: the id (<c>KEY-?a1b2c3</c>) the caller was told; the replay maps it to the new task.</param>
public sealed partial record QueuedWrite(
    string Key,
    DateTimeOffset At,
    string Rpc,
    Envelope Envelope,
    IMessage Payload,
    string? Placeholder)
{
    /// <summary>The longest line accepted, in UTF-8 bytes including its line end.</summary>
    public const int MaxLineBytes = 4096;

    /// <summary>The suffix of a queue file a replay has claimed: <c>&lt;yyyyMMdd&gt;.&lt;ulid&gt;.replaying</c>.</summary>
    public const string ClaimedSuffix = ".replaying";

    /// <summary>The file a line queued at <paramref name="at" /> goes to: <c>&lt;yyyyMMdd&gt;.jsonl</c> of the UTC date.</summary>
    public static string FileName(DateTimeOffset at)
    {
        return at.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".jsonl";
    }

    /// <summary>
    ///     True for a file name of the <see cref="FileName" /> form; side files such as
    ///     <c>&lt;yyyyMMdd&gt;.rejected.jsonl</c> are not.
    /// </summary>
    public static bool IsQueueFile(string fileName)
    {
        return QueueFilePattern().IsMatch(fileName);
    }

    /// <summary>The line as UTF-8 with its <c>\n</c>.</summary>
    public byte[] Encode()
    {
        var envelope = Envelope.Clone();
        envelope.IdempotencyKey = "";
        var payload = Payload.Descriptor.Parser.ParseFrom(Payload.ToByteString());
        payload.Descriptor.FindFieldByName("envelope")?.Accessor.Clear(payload);
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("key", Key);
            w.WriteString("at", At.ToUniversalTime());
            w.WriteString("rpc", Rpc);
            w.WritePropertyName("envelope");
            w.WriteRawValue(JsonFormatter.Default.Format(envelope));
            w.WritePropertyName("payload");
            w.WriteRawValue(JsonFormatter.Default.Format(payload));
            if (Placeholder is null)
                w.WriteNull("placeholder");
            else
                w.WriteString("placeholder", Placeholder);
            w.WriteEndObject();
        }

        buffer.WriteByte((byte)'\n');
        return buffer.ToArray();
    }

    /// <summary>
    ///     Parses a line written by <see cref="Encode" />; the payload is parsed as the input of <c>rpc</c>, an rpc of the
    ///     <c>Hub</c> or the <c>HubMemory</c> service (their rpc names never collide).
    /// </summary>
    /// <exception cref="FormatException">The line is not JSON of that shape, names no hub rpc, or its payload does not parse.</exception>
    public static QueuedWrite Decode(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var key = root.GetProperty("key").GetString() is { Length: > 0 } k
                ? k
                : throw new FormatException("the line has no key");
            var rpc = root.GetProperty("rpc").GetString() ?? "";
            var method = Hub.Descriptor.FindMethodByName(rpc) ?? HubMemory.Descriptor.FindMethodByName(rpc)
                ?? throw new FormatException($"'{rpc}' is not a hub rpc");
            var envelope = JsonParser.Default.Parse<Envelope>(root.GetProperty("envelope").GetRawText());
            var payload = JsonParser.Default.Parse(root.GetProperty("payload").GetRawText(), method.InputType);
            var placeholder = root.TryGetProperty("placeholder", out var p) && p.ValueKind != JsonValueKind.Null
                ? p.GetString()
                : null;
            return new QueuedWrite(key, root.GetProperty("at").GetDateTimeOffset(), rpc, envelope, payload,
                placeholder);
        }
        catch (Exception ex) when (ex is JsonException or InvalidProtocolBufferException or KeyNotFoundException
                                       or InvalidOperationException)
        {
            throw new FormatException($"not a queue line: {ex.Message}", ex);
        }
    }

    [GeneratedRegex(@"^[0-9]{8}\.jsonl\z")]
    private static partial Regex QueueFilePattern();
}