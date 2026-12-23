using System.Text;
using System.Text.Json;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Sessions;

namespace AgentsHub.Atlas;

/// <summary>
///     Session summaries in the push: one slot per section, so each is written in its own organisation and dropped
///     alone.
/// </summary>
public static class AtlasSessions
{
    public static IEnumerable<AtlasSlot> Slots(long orgId, IReadOnlyList<EdgeDraft> edges,
        IReadOnlyList<NodeDraft> opinions, IReadOnlyList<NodeAttrDraft> attrs)
    {
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(opinions);
        ArgumentNullException.ThrowIfNull(attrs);
        return SlotsOf(orgId, edges, opinions, attrs);
    }

    private static IEnumerable<AtlasSlot> SlotsOf(long orgId, IReadOnlyList<EdgeDraft> edges,
        IReadOnlyList<NodeDraft> opinions, IReadOnlyList<NodeAttrDraft> attrs)
    {
        var labels = opinions.ToLookup(o => o.Ref);
        foreach (var attr in attrs.Where(a => string.Equals(a.Node.Kind, NodeKinds.SessionSummary, StringComparison.Ordinal)))
        {
            var mine = edges.Where(e => e.From == attr.Node).ToList();
            var nodes = labels[attr.Node].Concat(mine.SelectMany(e => labels[e.To])).DistinctBy(n => n.Ref).ToList();
            yield return new AtlasSlot(orgId, SessionSummaryParser.Origin, attr.Node.Key, mine, nodes, Attrs: [attr]);
        }
    }

    /// <summary>Sections whose stamp the hub already holds are sent as kept, so nothing of them travels.</summary>
    public static AtlasSnapshot Unchanged(AtlasSnapshot snapshot, IReadOnlyDictionary<string, string> held)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(held);
        return held.Count == 0
            ? snapshot
            : snapshot with
            {
                Slots =
                [
                    .. snapshot.Slots.Select(s =>
                        IsSent(s) && held.TryGetValue(s.SourcePath, out var stamp) && s.Attrs is [var a]
                        && string.Equals(StampOf(a.Json), stamp, StringComparison.Ordinal)
                            ? Kept(s)
                            : s)
                ]
            };
    }

    public static int Sent(AtlasSnapshot snapshot)
    {
        return snapshot?.Slots.Count(IsSent) ?? 0;
    }

    public static AtlasSnapshot KeepAll(AtlasSnapshot snapshot)
    {
        return KeepOldest(snapshot, int.MaxValue);
    }

    /// <summary>
    ///     Keeps the oldest count sent sections back: over the cap the newest go, the rest wait for the next push.
    /// </summary>
    public static AtlasSnapshot KeepOldest(AtlasSnapshot snapshot, int count)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var oldest = snapshot.Slots.Where(IsSent).OrderBy(s => DateOf(s), StringComparer.Ordinal)
            .ThenBy(s => s.SourcePath, StringComparer.Ordinal)
            .Take(count).Select(s => s.SourcePath).ToHashSet(StringComparer.Ordinal);
        return snapshot with
        {
            Slots = [.. snapshot.Slots.Select(s => IsSent(s) && oldest.Contains(s.SourcePath) ? Kept(s) : s)]
        };
    }

    private static string DateOf(AtlasSlot s)
    {
        if (s.Attrs is not [var a])
            return "";
        try
        {
            using var doc = JsonDocument.Parse(a.Json);
            return doc.RootElement.TryGetProperty("date", out var d) && d.ValueKind == JsonValueKind.String
                ? d.GetString() ?? ""
                : "";
        }
        catch (JsonException)
        {
            return ""; // no date read: taken as the oldest
        }
    }

    private static bool IsSent(AtlasSlot s)
    {
        return !s.Keep && string.Equals(s.Origin, SessionSummaryParser.Origin, StringComparison.Ordinal);
    }

    private static AtlasSlot Kept(AtlasSlot s)
    {
        return s with { Edges = [], Nodes = [], Attrs = null, Keep = true };
    }

    /// <summary>
    ///     What the work-term rule reads of a section, the same on the write and on the plan's stamp check.
    /// </summary>
    public static string Words(string label, string? json,
        IEnumerable<(string Kind, string Key, string? Label)> references)
    {
        ArgumentNullException.ThrowIfNull(references);
        var words = new StringBuilder().Append(label).Append('\n');
        if (json is not null)
            words.Append(JsonStrings(json)).Append('\n');
        foreach (var (kind, key, targetLabel) in references)
        {
            words.Append(key).Append('\n');
            if (targetLabel is not null && kind is NodeKinds.File or NodeKinds.Commit)
                words.Append(targetLabel).Append('\n');
        }

        return words.ToString();
    }

    public static string Words(AtlasSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        var labels = slot.Nodes.GroupBy(n => n.Ref).ToDictionary(g => g.Key, g => g.First().Label);
        var self = new NodeRef(NodeKinds.SessionSummary, slot.SourcePath);
        return Words(labels.GetValueOrDefault(self) ?? "", slot.Attrs is [var a] ? a.Json : null,
            slot.Edges.Select(e => (e.To.Kind, e.To.Key, labels.TryGetValue(e.To, out var l) ? l : null)));
    }

    public static string? StampOf(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("stamp",
                                                                         out var s)
                                                                     && s.ValueKind == JsonValueKind.String
                ? s.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null; // no stamp read: the section is sent again
        }
    }

    /// <summary>Every string of a JSON document; one that does not parse is read as it is, never skipped.</summary>
    public static string JsonStrings(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var all = new StringBuilder();
            Walk(doc.RootElement, all);
            return all.ToString();
        }
        catch (JsonException)
        {
            return json;
        }

        static void Walk(JsonElement e, StringBuilder all)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.String:
                    all.Append(e.GetString()).Append('\n');
                    break;
                case JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject())
                        Walk(p.Value, all);
                    break;
                case JsonValueKind.Array:
                    foreach (var x in e.EnumerateArray())
                        Walk(x, all);
                    break;
            }
        }
    }
}
