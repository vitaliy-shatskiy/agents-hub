using System.Globalization;
using System.Text.Json;
using AgentsHub.Graph.Domain;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Graph;

public sealed partial class GraphService
{
    /// <summary>
    ///     A row's JSON past the cap: only the counted fields; a planned row keeps projectKey, which the path would
    ///     name wrongly.
    /// </summary>
    private static string CutJson(GraphNodeAttrView a, HashSet<string> fields)
    {
        if (string.Equals(a.Origin, PlannedOrigin, StringComparison.Ordinal))
            return Only(a.Json, [.. fields, "projectKey"]);
        return fields.Count == 0 ? "{}" : Only(a.Json, fields);
    }

    /// <summary>
    /// A cut selection as a set. Past the response cap a node's rows keep only the counted fields, so a card and the
    /// view's totals never disagree, and the set says it was capped.
    /// </summary>
    private ParsedSet Build(Selection sel, IReadOnlyDictionary<long, NodeView> nodes,
        ILookup<long, GraphNodeAttrView> attrs, IReadOnlyList<GraphEdge> edges,
        IReadOnlyList<SetField>? keep)
    {
        long chars = 0;
        var attrsCapped = false;
        var setNodes = new List<SetNode>(sel.Nodes.Count);
        foreach (var row in sel.Nodes)
        {
            var mine = attrs[row.Id].OrderBy(a => a.Origin, StringComparer.Ordinal)
                .ThenBy(a => a.SourcePath, StringComparer.Ordinal).ToList();
            var size = mine.Sum(a => (long)a.Json.Length);
            if (attrsCapped || chars + size > SetAttrChars)
            {
                // every row stays for the node's source, project keys and marks; only its JSON is cut
                attrsCapped |= mine.Count > 0;
                var fields = (keep ?? []).Where(f => string.Equals(f.NodeKind, row.Kind, StringComparison.Ordinal))
                    .Select(f => f.Field).ToHashSet(StringComparer.Ordinal);
                mine = [.. mine.Select(a => a with { Json = CutJson(a, fields) })];
            }
            else
            {
                chars += size;
            }

            setNodes.Add(new SetNode(nodes[row.Id], mine));
        }

        var refs = sel.Nodes.ToDictionary(n => n.Id, n => new NodeRef(n.Kind, n.Key));
        return new ParsedSet(setNodes, [.. edges.Select(e => new SetEdge(EdgeOf(e, refs), e.Line, e.Attrs))],
            sel.NodesCapped, sel.EdgesCapped, sel.EdgesTotal)
        {
            AttrsCapped = attrsCapped
        };
    }

    private static string Only(string json, HashSet<string> fields)
    {
        using var doc = JsonDocument.Parse(json);
        var kept = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (doc.RootElement.ValueKind == JsonValueKind.Object)
            foreach (var p in doc.RootElement.EnumerateObject().Where(p => fields.Contains(p.Name)))
                kept[p.Name] = p.Value;
        return AttrJson.Canonical(JsonSerializer.Serialize(kept));
    }

    /// <summary>
    ///     One field over the attribute rows, read in the store: distinct scalar values or summed array lengths; hidden
    ///     sources are not read.
    /// </summary>
    private static async Task<int> FieldCountAsync(SqliteConnection connection, SetField f, List<long> ids,
        List<string> origins, List<long> visible, SourceFilter? hidden,
        CancellationToken ct)
    {
        if (ids.Count == 0)
            return 0;
        using var cmd = connection.CreateCommand();
        const string Rows = """
                            FROM graph_NodeAttr a
                            WHERE a.IsRemoved = 0 AND a.NodeId IN (SELECT value FROM json_each($ids)) AND a.Origin IN (SELECT value FROM json_each($origins))
                              AND a.OrgId IN (SELECT value FROM json_each($orgs))
                              AND NOT EXISTS (SELECT 1 FROM json_each($hidden) h WHERE h.value = a.SourcePath COLLATE NOCASE)
                              AND NOT EXISTS (SELECT 1 FROM json_each($hiddenLike) h WHERE a.SourcePath LIKE h.value ESCAPE '\')
                            """;
        const string Distinct = "SELECT count(DISTINCT a.Json -> $path) " + Rows +
                                " AND json_type(a.Json, $path) NOT IN ('null', 'array', 'object')";
        const string Sum = "SELECT coalesce(sum(json_array_length(a.Json, $path)), 0) " + Rows +
                           " AND json_type(a.Json, $path) = 'array'";
        if (f.Op == SetFieldOp.Distinct)
            cmd.CommandText = Distinct;
        else
            cmd.CommandText = Sum;
        cmd.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids));
        cmd.Parameters.AddWithValue("$origins", JsonSerializer.Serialize(origins));
        cmd.Parameters.AddWithValue("$orgs", JsonSerializer.Serialize(visible));
        cmd.Parameters.AddWithValue("$hidden", JsonSerializer.Serialize(hidden?.Ascii ?? []));
        cmd.Parameters.AddWithValue("$hiddenLike", JsonSerializer.Serialize(hidden?.Patterns ?? []));
        cmd.Parameters.AddWithValue("$path", "$." + f.Field);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

}
