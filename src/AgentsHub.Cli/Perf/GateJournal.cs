using System.Globalization;
using System.Text.Json;

namespace AgentsHub.Cli.Perf;

/// <summary>
///     A landing gate's journal, <c>%LOCALAPPDATA%\agentshub-gate\journal.jsonl</c>, written by a program outside this
///     repository: one JSON line per slow test or step and per test that passed only on retry:
///     <c>{ms, at, commit, kind, id, seconds, limit, cpu, power}</c> and an optional <c>log</c> path.
/// </summary>
public static class GateJournal
{
    public const string Directory = "agentshub-gate", FileName = "journal.jsonl";

    /// <summary>The kinds the writer has; a row of another kind is counted, not listed.</summary>
    private static readonly HashSet<string> Kinds = new(["slow", "passed-after-retry"], StringComparer.Ordinal);

    /// <summary>
    ///     The rows at or after <paramref name="since" /> (null: all), grouped by id and kind; a line that is not a row is
    ///     counted as malformed, a row of a kind not in <see cref="Kinds" /> as unknown; neither is thrown.
    /// </summary>
    public static GateRead Read(IEnumerable<string> lines, DateTimeOffset? since)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var rows = new List<Row>();
        int malformed = 0, unknown = 0;
        foreach (var line in lines)
        {
            if (line.Length == 0)
                continue;
            if (Parse(line) is not { } row)
                malformed++;
            else if (since is not null && row.At is { } at && at < since)
                continue;
            else if (!Kinds.Contains(row.Kind))
                unknown++;
            else
                rows.Add(row);
        }

        return new GateRead([
            .. rows.GroupBy(r => (r.Id, r.Kind))
                .Select(g => new GateFlake(g.Key.Id, g.Key.Kind, g.Count(), g.Max(r => r.Seconds), g.Max(r => r.At),
                    g.OrderBy(r => r.At).LastOrDefault(r => r.Log is not null)?.Log))
                .OrderByDescending(f => f.Count).ThenBy(f => f.Name, StringComparer.Ordinal)
                .ThenBy(f => f.Kind, StringComparer.Ordinal)
        ], malformed, unknown);
    }

    private static Row? Parse(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || Text(r, "id") is not { } id || Text(r, "kind") is not { } kind)
                return null;
            return new Row(id, kind, Number(r, "seconds"), TimeOf(r), Text(r, "log"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The row's time: <c>ms</c> (epoch milliseconds), else <c>at</c>; null when neither reads.</summary>
    private static DateTimeOffset? TimeOf(JsonElement r)
    {
        if (r.TryGetProperty("ms", out var ms) && ms.ValueKind == JsonValueKind.Number && ms.TryGetInt64(out var epoch) &&
            epoch is >= 0 and <= 253402300799999)
            return DateTimeOffset.FromUnixTimeMilliseconds(epoch);
        return Text(r, "at") is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var when)
            ? when
            : null;
    }

    private static double? Number(JsonElement o, string name)
    {
        return o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)
            ? d
            : null;
    }

    private static string? Text(JsonElement o, string name)
    {
        return o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is
        { Length: > 0 } s
            ? s
            : null;
    }

    private sealed record Row(string Id, string Kind, double? Seconds, DateTimeOffset? At, string? Log);
}
