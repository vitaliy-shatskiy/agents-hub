using System.Linq.Expressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

/// <summary>
/// The explorer's reads: walk, edges among a set, independent paths, edge pages and search. Scope and admit
/// filters apply before any limit or page is cut.
/// </summary>
public sealed partial class GraphService
{
    private const int MaxDepth = 4;
    private const int MaxWalkNodes = 1000;
    private const int MaxAmongNodes = MaxWalkNodes + 1;
    private const int MaxAmongEdges = 4000;
    private const int MaxPathSteps = 6;
    private const int MaxPathCount = 3;
    private const int MaxVisitedASide = 2000;
    private const int MaxOtherEdges = 200;
    private const int AdmitChunk = 500;
    private const int LevelChunk = 200;
    private const int MaxSearchPages = 10;

    /// <summary>Source paths whose edges this reader leaves out; null = none.</summary>
    private SourceFilter? _hidden;

    public IGraphService WithoutSources(IReadOnlyCollection<string> hiddenSources)
    {
        ArgumentNullException.ThrowIfNull(hiddenSources);
        var view = (GraphService)MemberwiseClone();
        view._hidden = SourceFilter.Of(hiddenSources.Concat(_hidden?.Keys ?? []));
        return view;
    }

    public Task<WalkSet> WalkAsync(WalkQuery q, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(q);
        ArgumentNullException.ThrowIfNull(q.Orgs);
        ValidNode(q.Start);
        if (q.Depth is < 1 or > MaxDepth)
            throw new RefusedException($"depth {q.Depth} is outside 1..{MaxDepth}");
        if (q.NodeLimit is < 1 or > MaxWalkNodes)
            throw new RefusedException($"node limit {q.NodeLimit} is outside 1..{MaxWalkNodes}");
        if (q.Rules is { Count: 0 })
            throw new RefusedException("an empty list of walk rules walks nothing; give none for every kind");
        foreach (var r in q.Rules ?? [])
        {
            ValidEdge(r.Kind, 1);
            if (!Enum.IsDefined(r.Direction))
                throw new RefusedException($"walk direction {r.Direction} is not one of WalkDirection");
        }

        var outKinds = q.Rules?.Where(r => r.Direction != WalkDirection.In).Select(r => r.Kind).Distinct().ToList();
        var inKinds = q.Rules?.Where(r => r.Direction != WalkDirection.Out).Select(r => r.Kind).Distinct().ToList();
        var visible = q.Orgs.ToList();
        var (limit, admit, hidden) = (q.NodeLimit, q.Admit, _hidden);
        return ReadAsync(async (db, c) =>
        {
            var start = await VisibleNodeAsync(db, q.Start, visible, admit, c).ConfigureAwait(false);
            // level by level: a node is reached once, from the smallest (predecessor id, edge id) of its level
            var seen = new HashSet<long> { start.Id };
            var frontier = new List<long> { start.Id };
            var walked = new List<WalkNodeView>();
            var capped = false;
            for (var level = 1; level <= q.Depth && frontier.Count > 0 && !capped; level++)
            {
                var ids = frontier.ToHashSet();
                var edges = await Sourced(db.Edges
                        .Where(e => !e.IsRemoved && visible.Contains(e.OrgId)
                                                 && (((outKinds == null || outKinds.Contains(e.Kind)) &&
                                                      ids.Contains(e.FromId))
                                                     || ((inKinds == null || inKinds.Contains(e.Kind)) &&
                                                         ids.Contains(e.ToId)))), hidden)
                    .OrderBy(e => e.Id).Select(e => new { e.Id, e.FromId, e.ToId, e.Kind }).ToListAsync(c)
                    .ConfigureAwait(false);
                var reached = new Dictionary<long, (long Via, long Edge)>();
                foreach (var e in edges)
                {
                    if ((outKinds == null || outKinds.Contains(e.Kind)) && ids.Contains(e.FromId))
                        Offer(e.ToId, e.FromId, e.Id);
                    if ((inKinds == null || inKinds.Contains(e.Kind)) && ids.Contains(e.ToId))
                        Offer(e.FromId, e.ToId, e.Id);
                }

                // admit before the cut: a refused node takes no slot and sets no cap flag
                var slots = limit - walked.Count;
                var next = await AdmitLevelAsync(reached.Keys, slots, ids => LiveNodesAsync(db, ids, visible, c), View,
                    admit, c).ConfigureAwait(false);
                capped = next.Count > slots;
                frontier = [.. next.Take(slots).Select(n => n.Id)];
                foreach (var n in next.Take(slots))
                {
                    seen.Add(n.Id);
                    walked.Add(new WalkNodeView(View(n), level, reached[n.Id].Edge));
                }

                void Offer(long node, long via, long edge)
                {
                    if (seen.Contains(node))
                        return;
                    if (!reached.TryGetValue(node, out var best) || (via, edge).CompareTo(best) < 0)
                        reached[node] = (via, edge);
                }
            }

            return new WalkSet(View(start), walked, capped);
        }, ct);
    }

    public Task<EdgePage> EdgesAmongAsync(IReadOnlyCollection<long> nodeIds, IReadOnlyList<string>? kinds,
        IReadOnlyCollection<long> orgs,
        IReadOnlyCollection<long> firstIds, int limit, CancellationToken ct, AdmitNodes? admit = null)
    {
        ArgumentNullException.ThrowIfNull(nodeIds);
        ArgumentNullException.ThrowIfNull(orgs);
        ArgumentNullException.ThrowIfNull(firstIds);
        var ids = nodeIds.Distinct().ToList();
        if (ids.Count > MaxAmongNodes)
            throw new RefusedException($"edges among at most {MaxAmongNodes} nodes");
        if (limit is < 1 or > MaxAmongEdges)
            throw new RefusedException($"limit {limit} is outside 1..{MaxAmongEdges}");
        if (kinds is { Count: 0 })
            throw new RefusedException("an empty list of edge kinds finds nothing; give none for every kind");
        foreach (var k in kinds ?? [])
            ValidEdge(k, 1);
        var (wanted, visible, first) = (kinds?.ToList(), orgs.ToList(), firstIds.Distinct().ToList());
        var hidden = _hidden;
        return ReadAsync((db, c) => EdgesAmongAsync(db, ids, wanted, visible, first, limit, admit, hidden, c), ct);
    }

    public Task<GraphPathSet> PathsAsync(NodeRef from, NodeRef to, IReadOnlyCollection<long> orgs, CancellationToken ct,
        int maxSteps = 6, int maxPaths = 3,
        AdmitNodes? admit = null)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        ValidNode(from);
        ValidNode(to);
        if (from == to)
            throw new RefusedException("a path needs two different nodes");
        if (maxSteps is < 1 or > MaxPathSteps)
            throw new RefusedException($"max steps {maxSteps} is outside 1..{MaxPathSteps}");
        if (maxPaths is < 1 or > MaxPathCount)
            throw new RefusedException($"max paths {maxPaths} is outside 1..{MaxPathCount}");
        var visible = orgs.ToList();
        var hidden = _hidden;
        return ReadAsync(async (db, c) =>
        {
            var a = await VisibleNodeAsync(db, from, visible, admit, c).ConfigureAwait(false);
            var b = await VisibleNodeAsync(db, to, visible, admit, c).ConfigureAwait(false);
            if (a.Id == b.Id)
                throw new RefusedException("a path needs two different nodes");
            var search = new PathSearch(db, visible, admit, a, b, maxSteps, hidden);
            var paths = new List<(List<GraphNode> Nodes, List<GraphEdge> Edges)>();
            while (paths.Count < maxPaths && await search.ShortestAsync(c).ConfigureAwait(false) is { } path)
            {
                paths.Add(path);
                // the next path shares no middle node and no step with this one
                foreach (var n in path.Nodes.Skip(1).SkipLast(1))
                    search.Banned.Add(n.Id);
                for (var i = 0; i + 1 < path.Nodes.Count; i++)
                    search.BannedSteps.Add(Pair(path.Nodes[i].Id, path.Nodes[i + 1].Id));
            }

            var used = paths.SelectMany(p => p.Edges).Select(e => e.Id).ToHashSet();
            var nodes = paths.SelectMany(p => p.Nodes).Select(n => n.Id).Distinct().ToList();
            var others = nodes.Count == 0
                ? []
                : (await EdgesAmongAsync(db, nodes, null, visible, [], MaxOtherEdges + used.Count, null, hidden, c)
                    .ConfigureAwait(false))
                .Edges.Where(e => !used.Contains(e.Id)).Take(MaxOtherEdges).ToList();
            var refs = paths.SelectMany(p => p.Nodes).DistinctBy(n => n.Id)
                .ToDictionary(n => n.Id, n => new NodeRef(n.Kind, n.Key));
            return new GraphPathSet(
            [
                .. paths.Select(p =>
                    new GraphPathView([.. p.Nodes.Select(View)], [.. p.Edges.Select(e => EdgeOf(e, refs))]))
            ], others);
        }, ct);
    }

    public Task<NodeEdgePage> NodeEdgesAsync(NodeRef node, IReadOnlyCollection<long> orgs, long? afterEdgeId, int limit,
        CancellationToken ct,
        AdmitNodes? admit = null, IReadOnlyCollection<string>? admitKinds = null,
        IReadOnlyCollection<string>? origins = null,
        IReadOnlyCollection<string>? otherKinds = null)
    {
        return NodeEdgesCoreAsync(node, orgs, afterEdgeId, limit, admit, admitKinds, origins, otherKinds, NoNarrowing,
            ct);
    }

    public Task<NodeEdgePage> NodeEdgesNarrowedAsync(NodeRef node, IReadOnlyCollection<long> orgs, long? afterEdgeId,
        int limit, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? otherKinds, IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds,
        CancellationToken ct, AdmitNodes? admit = null,
        IReadOnlyCollection<string>? admitKinds = null)
    {
        return NodeEdgesCoreAsync(node, orgs, afterEdgeId, limit, admit, admitKinds,
            origins ?? throw new ArgumentNullException(nameof(origins)), otherKinds,
            originKinds, ct);
    }

    public Task<NodeMatchPage> FindNodesPageAsync(string text, int limit, IReadOnlyCollection<long> orgs,
        AdmitNodes admit, CancellationToken ct,
        string? kind = null, NodeKeyFilter? keys = null)
    {
        return FindNodesPageCoreAsync(text, limit, orgs, admit, kind, null, null,
            new Dictionary<string, List<string>>(), keys, ct);
    }

    private static IQueryable<GraphEdge> Sourced(IQueryable<GraphEdge> edges, SourceFilter? hidden)
    {
        if (hidden is null)
            return edges;
        var ascii = hidden.Ascii;
        if (ascii.Count > 0)
            edges = edges.Where(e =>
                e.SourcePath == null || !ascii.Contains(EF.Functions.Collate(e.SourcePath, "NOCASE")));
        foreach (var pattern in hidden.Patterns)
            edges = edges.Where(e => e.SourcePath == null || !EF.Functions.Like(e.SourcePath, pattern, "\\"));
        return edges;
    }

    // an id from elsewhere (removed, out of scope, refused, unknown) is ignored
    private static async Task<EdgePage> EdgesAmongAsync(GraphDbContext db, List<long> nodeIds, List<string>? kinds,
        List<long> visible, List<long> first,
        int limit, AdmitNodes? admit, SourceFilter? hidden, CancellationToken ct)
    {
        var live = await LiveNodesAsync(db, nodeIds, visible, ct).ConfigureAwait(false);
        var admitted = await AdmittedAsync([.. live.Select(View)], admit, ct).ConfigureAwait(false);
        var refs = live.Where(n => admitted.Contains(n.Id)).ToDictionary(n => n.Id, n => new NodeRef(n.Kind, n.Key));
        var ids = refs.Keys.ToList();
        var among = Sourced(db.Edges.Where(e => !e.IsRemoved && visible.Contains(e.OrgId) && ids.Contains(e.FromId) &&
                                                ids.Contains(e.ToId)
                                                && (kinds == null || kinds.Contains(e.Kind))), hidden);
        var total = await among.CountAsync(ct).ConfigureAwait(false);
        var head = first.Count == 0
            ? []
            : await among.Where(e => first.Contains(e.Id)).OrderBy(e => e.Id).Take(limit).ToListAsync(ct)
                .ConfigureAwait(false);
        var rest = head.Count == limit
            ? []
            : await among.Where(e => !first.Contains(e.Id)).OrderBy(e => e.Id).Take(limit - head.Count)
                .ToListAsync(ct).ConfigureAwait(false);
        List<GraphEdge> rows = [.. head, .. rest];
        return new EdgePage([.. rows.Select(e => EdgeOf(e, refs))], total);
    }

    private static (long, long) Pair(long x, long y)
    {
        return x < y ? (x, y) : (y, x);
    }

    private Task<NodeEdgePage> NodeEdgesCoreAsync(NodeRef node, IReadOnlyCollection<long> orgs, long? afterEdgeId,
        int limit, AdmitNodes? admit,
        IReadOnlyCollection<string>? admitKinds, IReadOnlyCollection<string>? origins,
        IReadOnlyCollection<string>? otherKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        ValidNode(node);
        var narrow = NarrowArgs(originKinds);
        ValidLimit(limit);
        foreach (var k in admitKinds ?? [])
            ValidNode(new NodeRef(k, k));
        var visible = orgs.ToList();
        var asked = admitKinds?.ToList();
        var wanted = origins?.Distinct(StringComparer.Ordinal).ToList();
        var farKinds = otherKinds?.Distinct(StringComparer.Ordinal).ToList();
        var after = afterEdgeId ?? long.MinValue;
        var hidden = _hidden;
        return ReadAsync(async (db, c) =>
        {
            var self = await VisibleNodeAsync(db, node, visible, admit, c).ConfigureAwait(false);
            var id = self.Id;
            var mine = Narrowed(db,
                Sourced(
                    db.Edges.Where(e =>
                        !e.IsRemoved && visible.Contains(e.OrgId) && (e.FromId == id || e.ToId == id) &&
                        (wanted == null || wanted.Contains(e.Origin))), hidden),
                narrow);
            // an edge's organisation does not vouch for its far end
            mine = mine.Where(e => db.Nodes.Any(o =>
                o.Id == (e.FromId == id ? e.ToId : e.FromId) && !o.IsRemoved && visible.Contains(o.OrgId)
                && (farKinds == null || farKinds.Contains(o.Kind))));
            if (admit is not null)
            {
                var ends = await mine.Select(e => e.FromId == id ? e.ToId : e.FromId).Distinct().ToListAsync(c)
                    .ConfigureAwait(false);
                // kind, key and organisation only: the label stands at the key
                var neighbours = (await db.Nodes.Where(o =>
                            ends.Contains(o.Id) && o.Id != id && (asked == null || asked.Contains(o.Kind)))
                        .Select(o => new { o.Id, o.Kind, o.Key, o.OrgId }).ToListAsync(c).ConfigureAwait(false))
                    .Select(o => new NodeView(o.Id, new NodeRef(o.Kind, o.Key), o.Key, o.OrgId, null, false)).ToList();
                var admitted = await AdmittedAsync(neighbours, admit, c).ConfigureAwait(false);
                var refused = neighbours.Where(o => !admitted.Contains(o.Id)).Select(o => o.Id).ToList();
                if (refused.Count > 0)
                    mine = mine.Where(e => !refused.Contains(e.FromId == id ? e.ToId : e.FromId));
            }

            var byKind = (await mine.GroupBy(e => e.Kind).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(c)
                    .ConfigureAwait(false))
                .ToDictionary(x => x.Key, x => x.Count, StringComparer.Ordinal);
            var total = await mine.CountAsync(c).ConfigureAwait(false);
            var rows = await mine.Where(e => e.Id > after).OrderBy(e => e.Id).Take(limit + 1).ToListAsync(c)
                .ConfigureAwait(false);
            var page = rows.Take(limit).ToList();
            var otherIds = page.Select(e => e.FromId == id ? e.ToId : e.FromId).Distinct().ToList();
            var others = await db.Nodes.Where(o => otherIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, c)
                .ConfigureAwait(false);
            var refs = others.Values.ToDictionary(o => o.Id, o => new NodeRef(o.Kind, o.Key));
            refs[id] = new NodeRef(self.Kind, self.Key);
            return new NodeEdgePage(
                [
                    .. page.Select(e => new NodeEdge(EdgeOf(e, refs), View(others[e.FromId == id ? e.ToId : e.FromId]),
                        e.FromId == id))
                ],
                total, byKind, rows.Count > limit);
        }, ct);
    }

    private async Task<IReadOnlyList<NodeMatch>> FindAdmittedAsync(string text, int limit,
        IReadOnlyCollection<long> orgs, string? kind, AdmitNodes admit,
        IReadOnlyCollection<string>? origins, IReadOnlyCollection<string>? nodeKinds,
        Dictionary<string, List<string>> narrow, CancellationToken ct)
    {
        return (await FindNodesPageCoreAsync(text, limit, orgs, admit, kind, origins, nodeKinds, narrow, null, ct)
            .ConfigureAwait(false)).Matches;
    }

    private Task<NodeMatchPage> FindNodesPageCoreAsync(string text, int limit, IReadOnlyCollection<long> orgs,
        AdmitNodes admit, string? kind,
        IReadOnlyCollection<string>? origins, IReadOnlyCollection<string>? nodeKinds,
        Dictionary<string, List<string>> narrow, NodeKeyFilter? keys,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(orgs);
        ArgumentNullException.ThrowIfNull(admit);
        if (kind is not null)
            ValidNode(new NodeRef(kind, text));
        ValidLimit(limit);
        var visible = orgs.ToList();
        var wanted = origins?.Distinct(StringComparer.Ordinal).ToList();
        var kinds = nodeKinds?.Distinct(StringComparer.Ordinal).ToList();
        var exact = Like(text.Trim());
        var byKey = KeyMatches(exact);
        var hidden = _hidden;
        return ReadAsync(async (db, c) =>
        {
            var nodes = Keyed(OfOrigins(db,
                db.Nodes.Where(n => !n.IsRemoved && visible.Contains(n.OrgId) && (kind == null || n.Kind == kind)),
                wanted, kinds,
                visible, hidden, narrow), keys);
            var found = new List<NodeMatch>();
            var keyIds = new List<long>();
            // the label group is read only after every key match was read
            var byKeys = await PagesAsync(nodes.Where(byKey), true, keyIds).ConfigureAwait(false);
            // the page cap says "more" only to a caller admitted a hit in this group, so refused rows never set
            // the flag
            var keyHits = found.Count;
            if (byKeys == false || (byKeys is null && keyHits > 0) || found.Count >= limit)
                return new NodeMatchPage(found, true);
            var labels =
                await PagesAsync(nodes.Where(n => !keyIds.Contains(n.Id) && EF.Functions.Like(n.Label, exact, "\\")),
                    false, []).ConfigureAwait(false);
            return new NodeMatchPage(found, labels == false || (labels is null && found.Count > keyHits));

            // true: read to the end; false: stopped by the limit; null: stopped by the page cap
            async Task<bool?> PagesAsync(IQueryable<GraphNode> group, bool isKey, List<long> read)
            {
                for (var pages = 0; pages < MaxSearchPages; pages++)
                {
                    var page = await group.OrderBy(n => n.Kind).ThenBy(n => n.Key).Skip(pages * limit).Take(limit)
                        .ToListAsync(c).ConfigureAwait(false);
                    read.AddRange(page.Select(n => n.Id));
                    var admitted = await AdmittedAsync([.. page.Select(View)], admit, c).ConfigureAwait(false);
                    var hits = page.Where(n => admitted.Contains(n.Id)).ToList();
                    var room = limit - found.Count;
                    found.AddRange(hits.Take(room).Select(n => new NodeMatch(View(n), isKey)));
                    if (hits.Count > room)
                        return false;
                    if (page.Count < limit)
                        return true;
                    if (found.Count == limit)
                        return false;
                }

                return null;
            }
        }, ct);
    }

    /// <summary>Drops card and file nodes the filter leaves out, never a row the caller would admit.</summary>
    private static IQueryable<GraphNode> Keyed(IQueryable<GraphNode> nodes, NodeKeyFilter? keys)
    {
        if (keys is null)
            return nodes;
        var (card, file) = (NodeKinds.Card, NodeKinds.File);
        var cards = SourceFilter.Of(keys.Cards);
        var (ascii, other) = (cards.Ascii, cards.Patterns.Count > 0);
        // with a card key outside ASCII, every card node with a non-ASCII character stays too
        nodes = nodes.Where(n =>
            n.Kind != card || ascii.Contains(EF.Functions.Collate(n.Key, "NOCASE")) ||
            (other && EF.Functions.Glob(n.Key, "*[^ -~]*")));
        // an any-case pattern of a non-ASCII key would match other keys of its length: such a key stays
        var hidden = SourceFilter.Of(keys.Hidden).Ascii;
        if (hidden.Count > 0)
            nodes = nodes.Where(n =>
                (n.Kind != card && n.Kind != file) || !hidden.Contains(EF.Functions.Collate(n.Key, "NOCASE")));
        return nodes;
    }

    /// <summary>A key equal to the pattern, or ending with it right after a /, @, :, . or a space.</summary>
    private static Expression<Func<GraphNode, bool>> KeyMatches(string exact)
    {
        string[] ends = ["%/" + exact, "%@" + exact, "%:" + exact, "%." + exact, "% " + exact];
        return n => EF.Functions.Like(n.Key, exact, "\\") || EF.Functions.Like(n.Key, ends[0], "\\") ||
                    EF.Functions.Like(n.Key, ends[1], "\\")
                    || EF.Functions.Like(n.Key, ends[2], "\\") || EF.Functions.Like(n.Key, ends[3], "\\") ||
                    EF.Functions.Like(n.Key, ends[4], "\\");
    }

    /// <summary>The live node, visible and admitted; otherwise it "does not exist", as a missing node.</summary>
    private static async Task<GraphNode> VisibleNodeAsync(GraphDbContext db, NodeRef r, List<long> visible,
        AdmitNodes? admit, CancellationToken ct)
    {
        var node = await NodeOrThrowAsync(db, r, ct).ConfigureAwait(false);
        if (!visible.Contains(node.OrgId) ||
            !(await AdmittedAsync([View(node)], admit, ct).ConfigureAwait(false)).Contains(node.Id))
            throw new NotFoundException($"node {r} does not exist");
        return node;
    }

    private static async Task<List<GraphNode>> LiveNodesAsync(GraphDbContext db, IEnumerable<long> ids,
        List<long> visible, CancellationToken ct)
    {
        var wanted = ids.ToList();
        return wanted.Count == 0
            ? []
            : await db.Nodes.Where(n => wanted.Contains(n.Id) && !n.IsRemoved && visible.Contains(n.OrgId))
                .ToListAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    ///     A level's admitted nodes by id, read in chunks until more than slots are admitted: then it does not fit.
    /// </summary>
    private static async Task<List<T>> AdmitLevelAsync<T>(IEnumerable<long> ids, int slots,
        Func<List<long>, Task<List<T>>> read, Func<T, NodeView> view,
        AdmitNodes? admit, CancellationToken ct)
    {
        var next = new List<T>();
        foreach (var chunk in ids.Order().Chunk(LevelChunk))
        {
            var nodes = (await read([.. chunk]).ConfigureAwait(false)).Select(n => (Node: n, View: view(n)))
                .OrderBy(n => n.View.Id).ToList();
            var admitted = await AdmittedAsync([.. nodes.Select(n => n.View)], admit, ct).ConfigureAwait(false);
            next.AddRange(nodes.Where(n => admitted.Contains(n.View.Id)).Select(n => n.Node));
            if (next.Count > slots)
                break;
        }

        return next;
    }

    /// <summary>The admitted ids, asked in chunks; only ids the filter was asked about (fails closed).</summary>
    private static async Task<HashSet<long>> AdmittedAsync(IReadOnlyList<NodeView> nodes, AdmitNodes? admit,
        CancellationToken ct)
    {
        var ids = nodes.Select(n => n.Id).ToHashSet();
        if (admit is null || nodes.Count == 0)
            return ids;
        var admitted = new HashSet<long>();
        foreach (var chunk in nodes.Chunk(AdmitChunk))
            admitted.UnionWith(await admit(chunk, ct).ConfigureAwait(false) ?? new HashSet<long>());
        ids.IntersectWith(admitted);
        return ids;
    }

    private static EdgeView EdgeOf(GraphEdge e, IReadOnlyDictionary<long, NodeRef> refs)
    {
        return new EdgeView(e.Id, refs[e.FromId], refs[e.ToId], e.Kind, e.Origin, e.SourcePath, e.Confidence, e.OrgId);
    }

    /// <summary>
    /// Sources a reader leaves out, compared ignoring case. A non-ASCII cased key is matched by an any-case LIKE, a
    /// superset: it leaves out more, never less.
    /// </summary>
    private sealed record SourceFilter(List<string> Keys, List<string> Ascii, List<string> Patterns)
    {
        public static SourceFilter Of(IEnumerable<string> keys)
        {
            List<string> all = [.. keys.Distinct(StringComparer.OrdinalIgnoreCase)];
            return new SourceFilter(all, [.. all.Where(k => !NeedsWildcards(k))],
                [.. all.Where(NeedsWildcards).Select(AnyCase)]);
        }
    }

    /// <summary>Bidirectional BFS, smaller frontier first, bounded per side, with deterministic tie-breaks.</summary>
    private sealed class PathSearch(
        GraphDbContext db,
        List<long> visible,
        AdmitNodes? admit,
        GraphNode a,
        GraphNode b,
        int maxSteps,
        SourceFilter? hidden)
    {
        /// <summary>Whether a node may be walked: live, of the scope, admitted; asked once.</summary>
        private readonly Dictionary<long, GraphNode?> _known = new() { [a.Id] = a, [b.Id] = b };

        public HashSet<long> Banned { get; } = [];

        public HashSet<(long, long)> BannedSteps { get; } = [];

        public async Task<(List<GraphNode> Nodes, List<GraphEdge> Edges)?> ShortestAsync(CancellationToken ct)
        {
            Side[] sides = [new(a.Id), new(b.Id)];
            while (sides[0].Depth + sides[1].Depth < maxSteps && sides[0].Frontier.Count > 0 &&
                   sides[1].Frontier.Count > 0)
            {
                var i = sides[0].Frontier.Count <= sides[1].Frontier.Count ? 0 : 1;
                var (me, other) = (sides[i], sides[1 - i]);
                var ids = me.Frontier.ToHashSet();
                var edges = await Sourced(
                        db.Edges.Where(e =>
                            !e.IsRemoved && visible.Contains(e.OrgId) &&
                            (ids.Contains(e.FromId) || ids.Contains(e.ToId))), hidden)
                    .OrderBy(e => e.Id).ToListAsync(ct).ConfigureAwait(false);
                var reached = new Dictionary<long, (long Via, GraphEdge Edge)>();
                foreach (var e in edges.Where(e => !BannedSteps.Contains(Pair(e.FromId, e.ToId))))
                {
                    if (ids.Contains(e.FromId))
                        Offer(e.ToId, e.FromId, e);
                    if (ids.Contains(e.ToId))
                        Offer(e.FromId, e.ToId, e);
                }

                // nearest first, read in chunks only until the side is full
                var room = Math.Max(0, MaxVisitedASide - me.Seen.Count);
                var next = new List<long>();
                foreach (var chunk in reached.Keys.Order().Chunk(LevelChunk))
                {
                    if (next.Count >= room)
                        break;
                    await LearnAsync(chunk, ct).ConfigureAwait(false);
                    next.AddRange(chunk.Where(id => _known[id] is not null).Take(room - next.Count));
                }

                me.Depth++;
                foreach (var id in next)
                    me.Seen[id] = (me.Depth, reached[id].Via, reached[id].Edge);
                me.Frontier = next;
                var meet = next.Where(other.Seen.ContainsKey)
                    .Select(id => (Length: me.Seen[id].Depth + other.Seen[id].Depth, Id: id))
                    .Where(m => m.Length <= maxSteps).DefaultIfEmpty((Length: -1, Id: 0L)).Min();
                if (meet.Length > 0)
                    return Build(sides[0], sides[1], meet.Id);

                void Offer(long node, long via, GraphEdge e)
                {
                    if (me.Seen.ContainsKey(node) || Banned.Contains(node))
                        return;
                    if (!reached.TryGetValue(node, out var best) || (via, e.Id).CompareTo((best.Via, best.Edge.Id)) < 0)
                        reached[node] = (via, e);
                }
            }

            return null;
        }

        /// <summary>
        ///     Reads the unknown nodes, live ones of the scope then admitted; the rest are remembered as refused.
        /// </summary>
        private async Task LearnAsync(IEnumerable<long> ids, CancellationToken ct)
        {
            var fresh = ids.Where(id => !_known.ContainsKey(id)).ToList();
            if (fresh.Count == 0)
                return;
            var live = await LiveNodesAsync(db, fresh, visible, ct).ConfigureAwait(false);
            var admitted = await AdmittedAsync([.. live.Select(View)], admit, ct).ConfigureAwait(false);
            foreach (var id in fresh)
                _known[id] = null;
            foreach (var n in live.Where(n => admitted.Contains(n.Id)))
                _known[n.Id] = n;
        }

        private (List<GraphNode> Nodes, List<GraphEdge> Edges) Build(Side fromSide, Side toSide, long meet)
        {
            var nodes = new List<GraphNode>();
            var edges = new List<GraphEdge>();
            for (var at = meet; at != a.Id; at = fromSide.Seen[at].Via)
            {
                nodes.Insert(0, _known[at]!);
                edges.Insert(0, fromSide.Seen[at].Edge!);
            }

            nodes.Insert(0, a);
            for (var at = meet; at != b.Id;)
            {
                var (_, via, edge) = toSide.Seen[at];
                edges.Add(edge!);
                nodes.Add(_known[via]!);
                at = via;
            }

            return (nodes, edges);
        }

        private sealed class Side(long start)
        {
            public Dictionary<long, (int Depth, long Via, GraphEdge? Edge)> Seen { get; } =
                new() { [start] = (0, 0, null) };

            public List<long> Frontier { get; set; } = [start];
            public int Depth { get; set; }
        }
    }
}