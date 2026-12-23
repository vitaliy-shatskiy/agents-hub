using System.Linq.Expressions;
using System.Reflection;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

/// <summary>
/// The Atlas's view reads (D167): the live edges of a view's origins with their end nodes and attribute rows,
/// scoped, cut and counted in the store.
/// </summary>
public sealed partial class GraphService
{
    public const int MaxSetNodes = 2000;

    public const int MaxSetEdges = 6000;

    /// <summary>
    ///     The most attribute JSON a set returns, in UTF-16 code units; past it ParsedSet.AttrsCapped is set.
    /// </summary>
    public const int MaxSetAttrChars = 8 * 1024 * 1024;

    /// <summary>The planned parser's origin: its rows' projectKey survives the cap.</summary>
    private const string PlannedOrigin = "parser:planned";

    public const int MaxTouchDirectories = 200;

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> NoNarrowing =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    private static readonly string
        NodeAttrEntity = typeof(GraphNodeAttr).GetCustomAttribute<LogEntityAttribute>()!.Name;

    private static readonly string[] TouchKinds = [EdgeKinds.Cites, EdgeKinds.Names, EdgeKinds.LinksTo];

    /// <summary>The cap in force; a test sets a small one.</summary>
    internal int SetAttrChars { get; set; } = MaxSetAttrChars;

    public Task<ParsedSet> ParsedSetAsync(IReadOnlyCollection<string> origins, IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyCollection<long> orgs, int nodeLimit,
        int edgeLimit, CancellationToken ct, AdmitNodes? admit = null, IReadOnlyList<SetField>? keep = null)
    {
        return ParsedSetNarrowedAsync(origins, nodeKinds, NoNarrowing, orgs, nodeLimit, edgeLimit, ct, admit, keep);
    }

    public Task<ParsedSet> ParsedSetNarrowedAsync(IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs, int nodeLimit,
        int edgeLimit, CancellationToken ct,
        AdmitNodes? admit = null, IReadOnlyList<SetField>? keep = null)
    {
        var (wanted, kinds, visible) = SetArgs(origins, nodeKinds, orgs, nodeLimit, edgeLimit);
        var narrow = NarrowArgs(originKinds);
        var hidden = _hidden;
        return ReadAsync(async (db, c) =>
        {
            var sel = await SelectAsync(db, wanted, kinds, visible, nodeLimit, edgeLimit, admit, hidden, narrow, c)
                .ConfigureAwait(false);
            var ids = sel.Nodes.Select(n => n.Id).ToList();
            var nodes = await db.Nodes.AsNoTracking().Where(n => ids.Contains(n.Id))
                .ToDictionaryAsync(n => n.Id, View, c).ConfigureAwait(false);
            var attrs = (await Sourced(db.NodeAttrs.AsNoTracking(), hidden)
                    .Where(a => !a.IsRemoved && ids.Contains(a.NodeId) && wanted.Contains(a.Origin) &&
                                visible.Contains(a.OrgId))
                    .Select(a => new { a.NodeId, a.Origin, a.SourcePath, a.Line, a.Json }).ToListAsync(c)
                    .ConfigureAwait(false))
                .Where(a => Brings(narrow, a.Origin, nodes[a.NodeId].Ref.Kind))
                .ToLookup(a => a.NodeId, a => new GraphNodeAttrView(a.Origin, a.SourcePath, a.Line, a.Json));
            var edgeIds = sel.Edges.Select(e => e.Id).ToList();
            var edges = await db.Edges.AsNoTracking().Where(e => edgeIds.Contains(e.Id)).OrderBy(e => e.Id)
                .ToListAsync(c).ConfigureAwait(false);
            return Build(sel, nodes, attrs, edges, keep);
        }, ct);
    }

    public Task<ParsedSet> ParsedSetAtAsync(IReadOnlyCollection<string> origins, IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyCollection<long> orgs,
        DateTimeOffset at, int nodeLimit, int edgeLimit, CancellationToken ct, AdmitNodes? admit = null,
        IReadOnlyList<SetField>? keep = null)
    {
        return ParsedSetAtNarrowedAsync(origins, nodeKinds, NoNarrowing, orgs, at, nodeLimit, edgeLimit, ct, admit,
            keep);
    }

    public Task<ParsedSet> ParsedSetAtNarrowedAsync(IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
        DateTimeOffset at, int nodeLimit, int edgeLimit,
        CancellationToken ct, AdmitNodes? admit = null, IReadOnlyList<SetField>? keep = null)
    {
        var (wanted, kinds, visible) = SetArgs(origins, nodeKinds, orgs, nodeLimit, edgeLimit);
        var narrow = NarrowArgs(originKinds);
        var hidden = _hidden;
        return ReadAsync(async (db, c) =>
        {
            var then = await SelectAtAsync(db, wanted, kinds, visible, at, hidden, narrow, c).ConfigureAwait(false);
            var sel = await CutAsync(then.Rows,
                    [.. then.Edges.Select(e => new SetEdgeRow(e.Id, e.FromId, e.ToId, e.Kind))], nodeLimit, edgeLimit,
                    admit, c)
                .ConfigureAwait(false);
            var kept = sel.Edges.Select(e => e.Id).ToHashSet();
            return Build(sel, then.Nodes, then.Attrs, [.. then.Edges.Where(e => kept.Contains(e.Id))], keep);
        }, ct);
    }

    public Task<ParsedNodeAt?> ParsedNodeAtAsync(NodeRef node, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds, IReadOnlyCollection<long> orgs,
        DateTimeOffset at, CancellationToken ct, AdmitNodes? admit = null)
    {
        return ParsedNodeAtNarrowedAsync(node, origins, nodeKinds, NoNarrowing, orgs, at, ct, admit);
    }

    public Task<ParsedNodeAt?> ParsedNodeAtNarrowedAsync(NodeRef node, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
        DateTimeOffset at, CancellationToken ct, AdmitNodes? admit = null)
    {
        var (wanted, kinds, visible) = SetArgs(origins, nodeKinds, orgs, MaxSetNodes, MaxSetEdges);
        var narrow = NarrowArgs(originKinds);
        var hidden = _hidden;
        return ReadAsync(async (db, c) =>
        {
            var then = await SelectAtAsync(db, wanted, kinds, visible, at, hidden, narrow, c).ConfigureAwait(false);
            // removed or not; a path key matches in any case, as in NodeAsync
            var row = then.Rows.FirstOrDefault(r =>
                          string.Equals(r.Kind, node.Kind, StringComparison.Ordinal) &&
                          string.Equals(r.Key, node.Key, StringComparison.Ordinal))
                      ?? (PathKeys.MatchesByCase(node.Key)
                          ? then.Rows.FirstOrDefault(r =>
                              string.Equals(r.Kind, node.Kind, StringComparison.Ordinal) &&
                              string.Equals(r.Key, node.Key, StringComparison.OrdinalIgnoreCase))
                          : null);
            if (row is null)
                return null;
            var nodeId = row.Id;
            // uncut: the node and its edges whatever the set's caps leave out
            var sel = await CutAsync(then.Rows,
                    [.. then.Edges.Select(e => new SetEdgeRow(e.Id, e.FromId, e.ToId, e.Kind))], int.MaxValue,
                    int.MaxValue, admit, c)
                .ConfigureAwait(false);
            if (!sel.Nodes.Any(n => n.Id == nodeId))
                return null;
            var kept = sel.Edges.Where(e => e.FromId == nodeId || e.ToId == nodeId).Select(e => e.Id).ToHashSet();
            var refs = sel.Nodes.ToDictionary(n => n.Id, n => new NodeRef(n.Kind, n.Key));
            var edges = then.Edges.Where(e => kept.Contains(e.Id))
                .Select(e => new NodeEdge(EdgeOf(e, refs), then.Nodes[e.FromId == nodeId ? e.ToId : e.FromId],
                    e.FromId == nodeId)).ToList();
            var attrs = then.Attrs[nodeId].OrderBy(a => a.Origin, StringComparer.Ordinal)
                .ThenBy(a => a.SourcePath, StringComparer.Ordinal).ToList();
            return (ParsedNodeAt?)new ParsedNodeAt(new SetNode(then.Nodes[nodeId], attrs), edges);
        }, ct);
    }

    public Task<ParsedSetCounts> ParsedSetCountsAsync(IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds, IReadOnlyCollection<long> orgs,
        int nodeLimit, int edgeLimit, IReadOnlyList<SetField> fields, CancellationToken ct, AdmitNodes? admit = null)
    {
        return ParsedSetCountsNarrowedAsync(origins, nodeKinds, NoNarrowing, orgs, nodeLimit, edgeLimit, fields, ct,
            admit);
    }

    public Task<ParsedSetCounts> ParsedSetCountsNarrowedAsync(IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs, int nodeLimit,
        int edgeLimit, IReadOnlyList<SetField> fields,
        CancellationToken ct, AdmitNodes? admit = null)
    {
        ArgumentNullException.ThrowIfNull(fields);
        foreach (var f in fields)
        {
            ValidNode(new NodeRef(f.NodeKind, f.Field));
            if (f.Field.Length == 0 || !f.Field.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_'))
                throw new RefusedException($"attribute field '{f.Field}' is not a plain top-level name");
        }

        var (wanted, kinds, visible) = SetArgs(origins, nodeKinds, orgs, nodeLimit, edgeLimit);
        var narrow = NarrowArgs(originKinds);
        var hidden = _hidden;
        return ReadAsync(async (db, c) =>
        {
            var sel = await SelectAsync(db, wanted, kinds, visible, nodeLimit, edgeLimit, admit, hidden, narrow, c)
                .ConfigureAwait(false);
            var counts = new Dictionary<SetField, int>();
            var connection = (SqliteConnection)db.Database.GetDbConnection();
            foreach (var f in fields)
                counts[f] = await FieldCountAsync(connection, f,
                        [.. sel.Nodes.Where(n => string.Equals(n.Kind, f.NodeKind, StringComparison.Ordinal)).Select(n => n.Id)], wanted, visible, hidden, c)
                    .ConfigureAwait(false);
            var kindOf = sel.Nodes.ToDictionary(n => n.Id, n => n.Kind); // the cut keeps only edges among its nodes
            return new ParsedSetCounts(
                sel.Nodes.GroupBy(n => n.Kind, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal),
                sel.Edges.GroupBy(e => e.Kind, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal),
                sel.NodesCapped, sel.EdgesCapped, sel.EdgesTotal, counts,
                sel.Edges.GroupBy(e => new EdgeEnds(kindOf[e.FromId], e.Kind, kindOf[e.ToId]))
                    .ToDictionary(g => g.Key, g => g.Count()));
        }, ct);
    }

    public Task<int> CountNodesAsync(string text, IReadOnlyCollection<string>? origins,
        IReadOnlyCollection<string>? nodeKinds, IReadOnlyCollection<long> orgs,
        AdmitNodes? admit, CancellationToken ct)
    {
        return CountNodesCoreAsync(text, origins, nodeKinds, NoNarrowing, orgs, admit, ct);
    }

    public Task<int> CountNodesNarrowedAsync(string text, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
        AdmitNodes? admit, CancellationToken ct)
    {
        return CountNodesCoreAsync(text, origins ?? throw new ArgumentNullException(nameof(origins)), nodeKinds,
            originKinds, orgs, admit, ct);
    }

    private static (List<string> Origins, List<string>? Kinds, List<long> Visible) SetArgs(
        IReadOnlyCollection<string> origins, IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyCollection<long> orgs, int nodeLimit, int edgeLimit)
    {
        ArgumentNullException.ThrowIfNull(origins);
        ArgumentNullException.ThrowIfNull(orgs);
        if (nodeLimit is < 1 or > MaxSetNodes)
            throw new RefusedException($"node limit {nodeLimit} is outside 1..{MaxSetNodes}");
        if (edgeLimit is < 1 or > MaxSetEdges)
            throw new RefusedException($"edge limit {edgeLimit} is outside 1..{MaxSetEdges}");
        foreach (var k in nodeKinds ?? [])
            ValidNode(new NodeRef(k, k));
        return ([.. origins.Distinct(StringComparer.Ordinal)], nodeKinds?.Distinct(StringComparer.Ordinal).ToList(),
            [.. orgs.Distinct()]);
    }

    private static Dictionary<string, List<string>> NarrowArgs(
        IReadOnlyDictionary<string, IReadOnlyList<string>>? originKinds)
    {
        var narrow = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (origin, kinds) in originKinds ?? NoNarrowing)
        {
            if (kinds is null)
                throw new ArgumentNullException(nameof(originKinds), $"origin {origin} narrows to no kind list");
            foreach (var k in kinds)
                ValidNode(new NodeRef(k, k));
            narrow[origin] = [.. kinds.Distinct(StringComparer.Ordinal)];
        }

        return narrow;
    }

    // an origin not narrowed brings every kind
    private static bool Brings(Dictionary<string, List<string>> narrow, string origin, string kind)
    {
        return !narrow.TryGetValue(origin, out var kinds) || kinds.Contains(kind);
    }

    /// <summary>The edges a narrowed origin brings: both ends of its kinds.</summary>
    private static IQueryable<GraphEdge> Narrowed(GraphDbContext db, IQueryable<GraphEdge> edges,
        Dictionary<string, List<string>> narrow)
    {
        foreach (var (origin, kinds) in narrow)
        {
            var of = db.Nodes.Where(n => kinds.Contains(n.Kind));
            edges = edges.Where(e =>
                e.Origin != origin || (of.Any(n => n.Id == e.FromId) && of.Any(n => n.Id == e.ToId)));
        }

        return edges;
    }

    /// <summary>The attribute rows a narrowed origin brings: on a node of its kinds.</summary>
    private static IQueryable<GraphNodeAttr> Narrowed(GraphDbContext db, IQueryable<GraphNodeAttr> attrs,
        Dictionary<string, List<string>> narrow)
    {
        foreach (var (origin, kinds) in narrow)
        {
            var of = db.Nodes.Where(n => kinds.Contains(n.Kind));
            attrs = attrs.Where(a => a.Origin != origin || of.Any(n => n.Id == a.NodeId));
        }

        return attrs;
    }

    /// <summary>
    /// The one selection behind the set and its counts. The admit filter runs over every node before any cut, and a
    /// refused node takes its edges with it; then nodes are cut to a fair share per kind (SetCut), then edges by id.
    /// Totals count before the cuts.
    /// </summary>
    private static async Task<Selection> SelectAsync(GraphDbContext db, List<string> origins, List<string>? kinds,
        List<long> visible, int nodeLimit, int edgeLimit,
        AdmitNodes? admit, SourceFilter? hidden, Dictionary<string, List<string>> narrow, CancellationToken ct)
    {
        if (origins.Count == 0)
            return new Selection([], [], false, false, 0);
        var liveNodes = db.Nodes.Where(n =>
            !n.IsRemoved && visible.Contains(n.OrgId) && (kinds == null || kinds.Contains(n.Kind)));
        var edges = await Narrowed(db, Sourced(db.Edges, hidden), narrow)
            .Where(e => !e.IsRemoved && origins.Contains(e.Origin) && visible.Contains(e.OrgId)
                        && liveNodes.Any(n => n.Id == e.FromId) && liveNodes.Any(n => n.Id == e.ToId))
            .OrderBy(e => e.Id).Select(e => new SetEdgeRow(e.Id, e.FromId, e.ToId, e.Kind)).ToListAsync(ct)
            .ConfigureAwait(false);
        var attributed = await Narrowed(db, Sourced(db.NodeAttrs, hidden), narrow)
            .Where(a => !a.IsRemoved && origins.Contains(a.Origin) && visible.Contains(a.OrgId) &&
                        liveNodes.Any(n => n.Id == a.NodeId))
            .Select(a => a.NodeId).Distinct().ToListAsync(ct).ConfigureAwait(false);
        var ids = edges.SelectMany(e => new[] { e.FromId, e.ToId }).Concat(attributed).Distinct().ToList();
        var nodes = await db.Nodes.Where(n => ids.Contains(n.Id)).OrderBy(n => n.Id)
            .Select(n => new SetNodeRow(n.Id, n.Kind, n.Key, n.OrgId))
            .ToListAsync(ct).ConfigureAwait(false);
        return await CutAsync(nodes, edges, nodeLimit, edgeLimit, admit, ct).ConfigureAwait(false);
    }

    /// <summary>
    ///     Admit filter first, then the node cut, then edges among the kept nodes; the total counts edges before the
    ///     cuts.
    /// </summary>
    private static async Task<Selection> CutAsync(List<SetNodeRow> nodes, List<SetEdgeRow> edges, int nodeLimit,
        int edgeLimit, AdmitNodes? admit, CancellationToken ct)
    {
        if (admit is not null)
        {
            // kind and key only: the label stands at the key
            var admitted =
                await AdmittedAsync(
                    [
                        .. nodes.Select(n =>
                            new NodeView(n.Id, new NodeRef(n.Kind, n.Key), n.Key, n.OrgId, null, false))
                    ], admit, ct)
                    .ConfigureAwait(false);
            nodes = [.. nodes.Where(n => admitted.Contains(n.Id))];
            edges = [.. edges.Where(e => admitted.Contains(e.FromId) && admitted.Contains(e.ToId))];
        }

        var kept = SetCut.FairByKind(nodes, n => n.Kind, nodeLimit);
        var keptIds = kept.Select(n => n.Id).ToHashSet();
        var among = edges.Where(e => keptIds.Contains(e.FromId) && keptIds.Contains(e.ToId)).Take(edgeLimit).ToList();
        return new Selection(kept, among, nodes.Count > nodeLimit, among.Count < edges.Count, edges.Count);
    }

    private Task<int> CountNodesCoreAsync(string text, IReadOnlyCollection<string>? origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
        AdmitNodes? admit, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(orgs);
        var narrow = NarrowArgs(originKinds);
        var visible = orgs.ToList();
        var wanted = origins?.Distinct(StringComparer.Ordinal).ToList();
        var kinds = nodeKinds?.Distinct(StringComparer.Ordinal).ToList();
        var exact = Like(text.Trim());
        var matches = KeyOrLabelMatches(exact);
        var hidden = _hidden;
        return ReadAsync(async (db, c) =>
        {
            var found = OfOrigins(db, db.Nodes.Where(n => !n.IsRemoved && visible.Contains(n.OrgId)), wanted, kinds,
                visible, hidden, narrow).Where(matches);
            if (admit is null)
                return await found.CountAsync(c).ConfigureAwait(false);
            // paged so that only admitted nodes count
            var total = 0;
            long after = 0;
            while (true)
            {
                var page = await found.Where(n => n.Id > after).OrderBy(n => n.Id).Take(AdmitChunk).ToListAsync(c)
                    .ConfigureAwait(false);
                if (page.Count == 0)
                    return total;
                total += (await AdmittedAsync([.. page.Select(View)], admit, c).ConfigureAwait(false)).Count;
                after = page[^1].Id;
            }
        }, ct);
    }

    // every node a search finds
    private static Expression<Func<GraphNode, bool>> KeyOrLabelMatches(string exact)
    {
        string[] ends = ["%/" + exact, "%@" + exact, "%:" + exact, "%." + exact, "% " + exact];
        return n => EF.Functions.Like(n.Key, exact, "\\") || EF.Functions.Like(n.Key, ends[0], "\\") ||
                    EF.Functions.Like(n.Key, ends[1], "\\")
                    || EF.Functions.Like(n.Key, ends[2], "\\") || EF.Functions.Like(n.Key, ends[3], "\\") ||
                    EF.Functions.Like(n.Key, ends[4], "\\")
                    || EF.Functions.Like(n.Label, exact, "\\");
    }

    /// <summary>
    /// The nodes a set holds before its cuts; null origins = every node. A row of a hidden source, or one a narrowed
    /// origin does not bring, makes no node a member.
    /// </summary>
    private static IQueryable<GraphNode> OfOrigins(GraphDbContext db, IQueryable<GraphNode> nodes,
        List<string>? origins, List<string>? kinds, List<long> visible,
        SourceFilter? hidden, Dictionary<string, List<string>> narrow)
    {
        if (origins is null)
            return kinds is null ? nodes : nodes.Where(n => kinds.Contains(n.Kind));
        var others = db.Nodes.Where(o =>
            !o.IsRemoved && visible.Contains(o.OrgId) && (kinds == null || kinds.Contains(o.Kind)));
        var (edges, attrs) = (Narrowed(db, Sourced(db.Edges, hidden), narrow),
            Narrowed(db, Sourced(db.NodeAttrs, hidden), narrow));
        return nodes.Where(n => (kinds == null || kinds.Contains(n.Kind)) && (
            edges.Any(e => !e.IsRemoved && origins.Contains(e.Origin) && visible.Contains(e.OrgId)
                           && ((e.FromId == n.Id && others.Any(o => o.Id == e.ToId)) ||
                               (e.ToId == n.Id && others.Any(o => o.Id == e.FromId))))
            || attrs.Any(a =>
                !a.IsRemoved && a.NodeId == n.Id && origins.Contains(a.Origin) && visible.Contains(a.OrgId))));
    }

    private static IQueryable<GraphNodeAttr> Sourced(IQueryable<GraphNodeAttr> attrs, SourceFilter? hidden)
    {
        if (hidden is null)
            return attrs;
        var ascii = hidden.Ascii;
        if (ascii.Count > 0)
            attrs = attrs.Where(a => !ascii.Contains(EF.Functions.Collate(a.SourcePath, "NOCASE")));
        foreach (var pattern in hidden.Patterns)
            attrs = attrs.Where(a => !EF.Functions.Like(a.SourcePath, pattern, "\\"));
        return attrs;
    }

    private sealed record SetNodeRow(long Id, string Kind, string Key, long OrgId);

    private sealed record SetEdgeRow(long Id, long FromId, long ToId, string Kind);

    private sealed record Selection(
        List<SetNodeRow> Nodes,
        List<SetEdgeRow> Edges,
        bool NodesCapped,
        bool EdgesCapped,
        int EdgesTotal);

    private sealed record StateAt(
        Dictionary<long, NodeView> Nodes,
        List<SetNodeRow> Rows,
        List<GraphEdge> Edges,
        ILookup<long, GraphNodeAttrView> Attrs);
}
