using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

public sealed partial class GraphService
{
    public Task<IReadOnlyList<NeighborView>> NeighborsAsync(NodeRef start, int hops, IReadOnlyList<string>? edgeKinds,
        int limit, CancellationToken ct,
        WalkDirection direction = WalkDirection.Both, IReadOnlyCollection<long>? orgs = null, AdmitNodes? admit = null)
    {
        var visible = orgs?.ToList();
        ValidWalk(hops, limit, edgeKinds, "an empty list of edge kinds walks nothing; give none for every kind");
        var kinds = edgeKinds?.ToList();
        var hidden = _hidden; // only a WithoutSources view leaves edges out
        return ReadAsync<IReadOnlyList<NeighborView>>(async (db, c) =>
        {
            var origin = await WalkStartAsync(db, start, visible, admit, c).ConfigureAwait(false);
            // level by level: a node is reached once, from the smallest (predecessor id, edge id) of its level
            var seen = new Dictionary<long, (int Hops, long Via, string Step, GraphEdge Edge)>
            { [origin.Id] = (0, 0, "", null!) };
            var frontier = new List<long> { origin.Id };
            var order = new List<long>();
            for (var level = 1; level <= hops && frontier.Count > 0 && order.Count < limit; level++)
            {
                var ids = frontier.ToHashSet();
                var edges = await Sourced(LevelEdges(db.Edges, ids, kinds, visible, direction), hidden)
                    .OrderBy(e => e.Id).ToListAsync(c).ConfigureAwait(false);
                var reached = Reach(edges, ids, direction, seen);
                // a refused node is not reached, takes no slot of the limit and is never walked through
                var live = await LiveAsync(db, [.. reached.Keys], visible, admit, c).ConfigureAwait(false);
                // nothing past the limit is returned or walked through
                frontier = [.. reached.Keys.Where(live.Contains).Order().Take(limit - order.Count)];
                foreach (var id in frontier)
                {
                    var (via, step, edge) = reached[id];
                    seen[id] = (level, via, step, edge);
                    order.Add(id);
                }
            }

            var pick = order.Take(limit).ToList();
            var views = await db.Nodes.Where(n => pick.Contains(n.Id)).ToDictionaryAsync(n => n.Id, c)
                .ConfigureAwait(false);
            return [.. pick.Select(id => Neighbor(id, origin.Id, seen, views))];
        }, ct);
    }

    public Task<IReadOnlyList<NeighborView>> NeighborsOfAnyAsync(IReadOnlyList<NodeRef> starts, int hops,
        IReadOnlyList<string> edgeKinds, int limit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(starts);
        ArgumentNullException.ThrowIfNull(edgeKinds);
        ValidWalk(hops, limit, edgeKinds, "an empty list of edge kinds walks nothing");
        var kinds = edgeKinds.ToList();
        var hidden = _hidden;
        return ReadAsync<IReadOnlyList<NeighborView>>(async (db, c) =>
        {
            var seen = new Dictionary<long, (int Hops, GraphEdge? Edge)>();
            var frontier = await StartIdsAsync(db, starts, seen, c).ConfigureAwait(false);
            var order = new List<long>();
            for (var level = 1; level <= hops && frontier.Count > 0 && order.Count < limit; level++)
            {
                var ids = frontier.ToHashSet();
                var edges = await Sourced(
                        db.Edges.Where(e =>
                            !e.IsRemoved && kinds.Contains(e.Kind) && (ids.Contains(e.FromId) || ids.Contains(e.ToId))),
                        hidden)
                    .OrderBy(e => e.Id).ToListAsync(c).ConfigureAwait(false);
                var reached = ReachAny(edges, ids, seen);
                var nextIds = reached.Keys.ToList();
                var live = (await db.Nodes.Where(n => nextIds.Contains(n.Id) && !n.IsRemoved).Select(n => n.Id)
                    .ToListAsync(c).ConfigureAwait(false)).ToHashSet();
                frontier = [.. reached.Keys.Where(live.Contains).Order().Take(limit - order.Count)];
                foreach (var id in frontier)
                {
                    seen[id] = (level, reached[id]);
                    order.Add(id);
                }
            }

            var views = await db.Nodes.Where(n => order.Contains(n.Id)).ToDictionaryAsync(n => n.Id, c)
                .ConfigureAwait(false);
            return
            [
                .. order.Select(id =>
                {
                    var (h, edge) = seen[id];
                    return new NeighborView(View(views[id]), h, [], edge!.Origin, edge.SourcePath);
                })
            ];
        }, ct);
    }

    private static void ValidWalk(int hops, int limit, IReadOnlyList<string>? edgeKinds, string emptyKinds)
    {
        if (hops is < 1 or > MaxHops)
            throw new RefusedException($"hops {hops} is outside 1..{MaxHops}");
        if (limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxLimit}");
        if (edgeKinds is { Count: 0 })
            throw new RefusedException(emptyKinds);
        foreach (var k in edgeKinds ?? [])
            ValidEdge(k, 1);
    }

    private static async Task<GraphNode> WalkStartAsync(GraphDbContext db, NodeRef start,
        List<long>? visible, AdmitNodes? admit, CancellationToken c)
    {
        var origin = await NodeOrThrowAsync(db, start, c).ConfigureAwait(false);
        if (visible is not null && !visible.Contains(origin.OrgId))
            throw new NotFoundException($"node {start} does not exist");
        if (admit is not null && (await AdmittedAsync([View(origin)], admit, c).ConfigureAwait(false)).Count == 0)
            throw new NotFoundException($"node {start} does not exist");
        return origin;
    }

    private static IQueryable<GraphEdge> LevelEdges(IQueryable<GraphEdge> edges, HashSet<long> ids,
        List<string>? kinds, List<long>? visible, WalkDirection direction)
    {
        return edges.Where(e => !e.IsRemoved && (kinds == null || kinds.Contains(e.Kind)) &&
                                (visible == null || visible.Contains(e.OrgId))
                                && ((direction != WalkDirection.In && ids.Contains(e.FromId)) ||
                                    (direction != WalkDirection.Out && ids.Contains(e.ToId))));
    }

    /// <summary>The nodes a level reaches, each from its smallest (predecessor id, edge id).</summary>
    private static Dictionary<long, (long Via, string Step, GraphEdge Edge)> Reach(List<GraphEdge> edges,
        HashSet<long> ids, WalkDirection direction, Dictionary<long, (int Hops, long Via, string Step, GraphEdge Edge)> seen)
    {
        var reached = new Dictionary<long, (long Via, string Step, GraphEdge Edge)>();
        foreach (var e in edges)
        {
            if (direction != WalkDirection.In && ids.Contains(e.FromId))
                Offer(reached, seen, (e.ToId, e.FromId, e.Kind + ">"), e);
            if (direction != WalkDirection.Out && ids.Contains(e.ToId))
                Offer(reached, seen, (e.FromId, e.ToId, "<" + e.Kind), e);
        }

        return reached;
    }

    private static void Offer(Dictionary<long, (long Via, string Step, GraphEdge Edge)> reached,
        Dictionary<long, (int Hops, long Via, string Step, GraphEdge Edge)> seen,
        (long Node, long Via, string Step) to, GraphEdge e)
    {
        if (seen.ContainsKey(to.Node))
            return;
        if (!reached.TryGetValue(to.Node, out var best) || (to.Via, e.Id).CompareTo((best.Via, best.Edge.Id)) < 0)
            reached[to.Node] = (to.Via, to.Step, e);
    }

    private static async Task<HashSet<long>> LiveAsync(GraphDbContext db, List<long> nextIds, List<long>? visible,
        AdmitNodes? admit, CancellationToken c)
    {
        var liveNodes = db.Nodes.Where(n =>
            nextIds.Contains(n.Id) && !n.IsRemoved && (visible == null || visible.Contains(n.OrgId)));
        return (await (await AdmittedOnlyAsync(liveNodes, admit, c).ConfigureAwait(false)).Select(n => n.Id)
                .ToListAsync(c).ConfigureAwait(false))
            .ToHashSet();
    }

    private static NeighborView Neighbor(long id, long originId,
        Dictionary<long, (int Hops, long Via, string Step, GraphEdge Edge)> seen, Dictionary<long, GraphNode> views)
    {
        var path = new List<string>();
        for (var at = id; at != originId; at = seen[at].Via)
            path.Insert(0, seen[at].Step);
        var (h, _, _, edge) = seen[id];
        return new NeighborView(View(views[id]), h, path, edge.Origin, edge.SourcePath);
    }

    // one query per kind; what it misses (another casing, or nothing) is looked for one by one
    private static async Task<List<long>> StartIdsAsync(GraphDbContext db, IReadOnlyList<NodeRef> starts,
        Dictionary<long, (int Hops, GraphEdge? Edge)> seen, CancellationToken c)
    {
        var frontier = new List<long>();
        foreach (var byKind in starts.Distinct().GroupBy(s => s.Kind, StringComparer.Ordinal))
        {
            var keys = byKind.Select(s => s.Key).ToList();
            var exact = await db.Nodes.Where(n => n.Kind == byKind.Key && keys.Contains(n.Key) && !n.IsRemoved)
                .ToListAsync(c).ConfigureAwait(false);
            frontier.AddRange(exact.Select(n => n.Id).Where(id => seen.TryAdd(id, (0, null))));
            var found = exact.Select(n => n.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var start in byKind.Where(s => !found.Contains(s.Key)))
                if (await FindAsync(db, start, c).ConfigureAwait(false) is { } origin &&
                    seen.TryAdd(origin.Id, (0, null)))
                    frontier.Add(origin.Id);
        }

        return frontier;
    }

    private static Dictionary<long, GraphEdge> ReachAny(List<GraphEdge> edges, HashSet<long> ids,
        Dictionary<long, (int Hops, GraphEdge? Edge)> seen)
    {
        var reached = new Dictionary<long, GraphEdge>();
        foreach (var e in edges)
        {
            if (ids.Contains(e.FromId) && !seen.ContainsKey(e.ToId))
                reached.TryAdd(e.ToId, e);
            if (ids.Contains(e.ToId) && !seen.ContainsKey(e.FromId))
                reached.TryAdd(e.FromId, e);
        }

        return reached;
    }
}
