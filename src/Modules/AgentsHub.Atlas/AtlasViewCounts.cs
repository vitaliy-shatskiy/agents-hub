using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Atlas;

/// <summary>
/// Per-view node, edge and unit counts of a snapshot, for a parity check. Keys are in ordinal order, so one snapshot
/// gives one text whatever order its slots came in.
/// </summary>
public static class AtlasViewCounts
{
    /// <summary>The view's name in the counts (kebab case, as the site's URL names it).</summary>
    public static string NameOf(AtlasView view)
    {
        return view switch
        {
            AtlasView.DataModel => "data-model",
            _ => JsonNamingPolicy.KebabCaseLower.ConvertName(view.ToString())
        };
    }

    public static string Json(AtlasSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var views = new JsonObject();
        foreach (var def in AtlasViews.All.OrderBy(d => NameOf(d.View), StringComparer.Ordinal))
            views[NameOf(def.View)] = Of(def, snapshot);
        return new JsonObject { ["views"] = views }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static JsonObject Of(AtlasViewDef def, AtlasSnapshot snapshot)
    {
        var origins = def.Origins.ToHashSet(StringComparer.Ordinal);
        var slots = snapshot.Slots.Where(s => origins.Contains(s.Origin)).ToList();

        // a narrowed origin brings only its kinds
        bool Reads(NodeRef n, string origin)
        {
            return (def.NodeKinds is null || def.NodeKinds.Contains(n.Kind))
                   && (!def.OriginKinds.TryGetValue(origin, out var only) || only.Contains(n.Kind));
        }

        var nodes = new HashSet<NodeRef>();
        var edges = new HashSet<(NodeRef From, string Kind, NodeRef To)>();
        foreach (var s in slots)
        {
            foreach (var e in s.Edges.Where(e => Reads(e.From, s.Origin) && Reads(e.To, s.Origin)))
                edges.Add((e.From, e.Kind, e.To));
            foreach (var n in s.Edges.SelectMany(e => new[] { e.From, e.To }).Concat(s.Nodes.Select(n => n.Ref))
                         .Concat((s.Attrs ?? []).Select(a => a.Node)).Where(n => Reads(n, s.Origin)))
                nodes.Add(n);
        }

        // what the push observed first, then the view's origins in order
        List<JsonElement> AttrsOf(NodeRef node)
        {
            return
            [
                .. def.Origins.OrderBy(o => AtlasIngest.NonParserOrigins.Contains(o, StringComparer.Ordinal) ? 0 : 1)
                    .SelectMany(o => slots.Where(s => s.Origin == o).OrderBy(s => s.SourcePath, StringComparer.Ordinal))
                    .SelectMany(s => (s.Attrs ?? []).Where(a => a.Node == node && Reads(a.Node, s.Origin)))
                    .Select(a => Parse(a.Json)).Where(a => a.ValueKind == JsonValueKind.Object)
            ];
        }

        var view = new JsonObject
        {
            ["nodes"] = Counted(nodes.GroupBy(n => n.Kind, StringComparer.Ordinal).Select(g => (g.Key, g.Count()))),
            ["edges"] = Counted(edges.GroupBy(e => e.Kind, StringComparer.Ordinal).Select(g => (g.Key, g.Count())))
        };
        var ordered = nodes.OrderBy(n => n.Kind, StringComparer.Ordinal).ThenBy(n => n.Key, StringComparer.Ordinal)
            .ToList();

        int Arrays(string kind, string field, Func<JsonElement, bool>? where = null)
        {
            return ordered.Where(n => n.Kind == kind).SelectMany(AttrsOf)
                .Sum(a => a.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Array
                    ? v.EnumerateArray().Count(x => where is null || where(x))
                    : 0);
        }

        string? Text(NodeRef n, string field)
        {
            return AttrsOf(n).Select(a =>
                    a.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null)
                .FirstOrDefault(v => v is not null);
        }

        switch (def.View)
        {
            case AtlasView.DataModel:
                view["tables"] = nodes.Count(n => n.Kind == NodeKinds.Table);
                view["columns"] = Arrays(NodeKinds.Table, "columns");
                view["keys"] = Arrays(NodeKinds.Table, "columns",
                    c => c.ValueKind == JsonValueKind.Object && c.TryGetProperty("key", out var k) &&
                         k.ValueKind == JsonValueKind.String && k.GetString() == "pk");
                view["indexes"] = Arrays(NodeKinds.Table, "indexes");
                // a context file's edge to its snapshot is no table reference
                view["references"] = edges.Count(e =>
                    e.Kind == EdgeKinds.References && e.From.Kind == NodeKinds.Table && e.To.Kind == NodeKinds.Table);
                // one reference per pair of tables: a foreign key when a column is a model key, soft when none is
                var columns = slots.SelectMany(s => s.Edges).Where(e =>
                        e.Kind == EdgeKinds.References && e.From.Kind == NodeKinds.Table &&
                        e.To.Kind == NodeKinds.Table)
                    .GroupBy(e => (e.From, e.To)).Select(g => Soft(g.First().Attrs)).ToList();
                view["foreignKeys"] = columns.Sum(c => c.Count(soft => !soft));
                view["softReferences"] = columns.Count(c => c.Count > 0 && c.All(soft => soft));
                break;
            case AtlasView.Matrix:
                view["projects"] = nodes.Count(n => n.Kind is NodeKinds.SolutionProject or NodeKinds.TestProject);
                view["packages"] = nodes.Count(n => n.Kind == NodeKinds.Package);
                view["references"] = edges.Count(e => e.Kind == EdgeKinds.References);
                view["versions"] = ordered.Count(n => n.Kind == NodeKinds.Package && Text(n, "version") is not null);
                break;
            case AtlasView.Decisions:
                view["byState"] = Counted(ordered.Where(n => n.Kind == NodeKinds.Decision)
                    .GroupBy(n => Text(n, "state") ?? "none", StringComparer.Ordinal).Select(g => (g.Key, g.Count())));
                break;
            case AtlasView.Dynamic:
                view["scenarios"] = nodes.Count(n => n.Kind == NodeKinds.Scenario);
                view["steps"] = Counted(ordered.Where(n => n.Kind == NodeKinds.Scenario).Select(n => (n.Key,
                    AttrsOf(n).Sum(a =>
                        a.TryGetProperty("steps", out var v) && v.ValueKind == JsonValueKind.Array
                            ? v.GetArrayLength()
                            : 0))));
                break;
            case AtlasView.Deployment:
                // nodes without a state (the install script's file node) are not counted
                view["byState"] = Counted(ordered.Select(n => Text(n, "state")).OfType<string>()
                    .GroupBy(v => v, StringComparer.Ordinal).Select(g => (g.Key, g.Count())));
                break;
            case AtlasView.Hooks:
                var events = new JsonObject();
                foreach (var g in ordered.Where(n => n.Kind == NodeKinds.Hook).SelectMany(n => AttrsOf(n)
                                 .Where(a => a.TryGetProperty("event", out var e) &&
                                             e.ValueKind == JsonValueKind.String)
                                 .Select(a => (Event: a.GetProperty("event").GetString()!,
                                     Order: a.TryGetProperty("order", out var o) && o.TryGetInt32(out var i)
                                         ? i
                                         : int.MaxValue, n.Key)))
                             .GroupBy(h => h.Event, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
                    events[g.Key] = new JsonArray([
                        .. g.OrderBy(h => h.Order).ThenBy(h => h.Key, StringComparer.Ordinal)
                            .Select(h => (JsonNode)h.Key)
                    ]);
                view["perEvent"] = events;
                break;
        }

        return view;
    }

    /// <summary>Per column of a reference, whether it is soft; none for an edge without such attributes.</summary>
    private static List<bool> Soft(string? attrs)
    {
        var o = attrs is null ? default : Parse(attrs);
        return o.ValueKind == JsonValueKind.Object && o.TryGetProperty("refs", out var refs) &&
               refs.ValueKind == JsonValueKind.Array
            ?
            [
                .. refs.EnumerateArray().Select(r =>
                    r.ValueKind == JsonValueKind.Object && r.TryGetProperty("soft", out var s) &&
                    s.ValueKind == JsonValueKind.True)
            ]
            : [];
    }

    private static JsonObject Counted(IEnumerable<(string Key, int Count)> counts)
    {
        var o = new JsonObject();
        foreach (var (key, count) in counts.OrderBy(c => c.Key, StringComparer.Ordinal))
            o[key] = count;
        return o;
    }

    private static JsonElement Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return default; // a row that is no JSON counts nothing: the ingest refuses it itself
        }
    }
}