using System.Reflection;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Storage;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The Graph explorer's reads (D111). Every read resolves its scope first (<see cref="GraphScopes" />, D161) and
///     passes its organisations and memory filter (<see cref="GraphMemory" />) to the module, which applies them before
///     any limit or page: nothing unseen is returned, counted or walked through.
/// </summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class GraphQueries
{
    public const int MaxNodes = 1000,
        MaxEdges = 4000,
        MaxSearch = 50,
        MaxSearchText = 256,
        MaxNodeEdges = 100,
        MaxSteps = 6,
        MaxNeighbourhood = 3,
        MaxImpact = 4;

    private const string EdgeCursor = "ge";

    /// <summary>Every edge kind, by name.</summary>
    public static IReadOnlyList<string> Kinds { get; } =
    [
        .. typeof(EdgeKinds).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).Order(StringComparer.Ordinal)
    ];

    /// <summary>Neighbourhood: every kind both ways.</summary>
    public static IReadOnlyList<GraphWalkRule> NeighbourhoodRules { get; } =
        [.. Kinds.Select(k => new GraphWalkRule(k, GraphDirection.Both))];

    /// <summary>
    ///     Impact: what depends on the focus - against the arrow (what cites, holds, runs ... it), along <c>blocks</c>
    ///     (what it blocks).
    /// </summary>
    public static IReadOnlyList<GraphWalkRule> ImpactRules { get; } =
        [.. Kinds.Select(k => new GraphWalkRule(k, string.Equals(k, EdgeKinds.Blocks, StringComparison.Ordinal) ? GraphDirection.Out : GraphDirection.In))];

    /// <summary>
    ///     The walk from <paramref name="focus" />; at most 1,000 nodes and 4,000 edges. With <paramref name="asOf" />, rows
    ///     are read as of that instant (D154; visibility as now) and compared with the current walk.
    /// </summary>
    public async Task<GraphWalk> GetGraphWalkAsync(string focus, GraphWalkMode mode, int depth,
        IResolverContext context, [Service] TimeProvider time,
        CancellationToken ct, GraphScopeInput? scope = null, DateTimeOffset? asOf = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        GraphRead.EnsureOn(context);
        var max = mode == GraphWalkMode.Impact ? MaxImpact : MaxNeighbourhood;
        if (depth < 1 || depth > max)
            throw new RefusedException($"depth {depth} is outside 1..{max} for {mode}");
        var read = await GraphRead.OpenAsync(context, scope, ct, true).ConfigureAwait(false);
        var rules = mode == GraphWalkMode.Impact ? ImpactRules : NeighbourhoodRules;
        var kinds = rules.Select(r => r.Kind).ToList();
        var query = new WalkQuery(ParseRef(focus), depth,
            [.. rules.Select(r => new WalkRule(r.Kind, Walk(r.Direction)))], read.Orgs, MaxNodes,
            asOf is { } then ? read.AdmitAsOf(then) : read.Admit);
        var walk = asOf is { } at
            ? await read.Graph.WalkAsOfAsync(query, at, ct).ConfigureAwait(false)
            : await read.Graph.WalkAsync(query, ct).ConfigureAwait(false);
        List<NodeView> views = [walk.Start, .. walk.Nodes.Select(n => n.Node)];
        var page = await EdgesAsync(read, walk, kinds, asOf, ct).ConfigureAwait(false);
        var nodes = await read.NodesAsync(views, ct, asOf).ConfigureAwait(false);
        var orgOf = OrgsOf(views);
        var compared = asOf is { } instant
            ? await CompareAsync(read, query, kinds, walk, page, instant, ct).ConfigureAwait(false)
            : null;
        return new GraphWalk(nodes[0], nodes, [.. page.Edges.Select(e => read.Edge(e, orgOf))], rules, walk.NodesCapped,
            page.Total,
            page.Total > MaxEdges, time.GetUtcNow(), compared);
    }

    /// <summary>The edges among the walk's nodes, its own steps first: now, or as of <paramref name="asOf" />.</summary>
    private static Task<EdgePage> EdgesAsync(GraphRead read, WalkSet walk, IReadOnlyList<string> kinds,
        DateTimeOffset? asOf, CancellationToken ct)
    {
        List<long> ids = [walk.Start.Id, .. walk.Nodes.Select(n => n.Node.Id)];
        List<long> steps = [.. walk.Nodes.Select(n => n.ViaEdgeId)];
        return asOf is { } at
            ? read.Graph.EdgesAmongAsOfAsync(ids, kinds, read.Orgs, steps, MaxEdges, at, ct)
            : read.Graph.EdgesAmongAsync(ids, kinds, read.Orgs, steps, MaxEdges, ct);
    }

    /// <summary>
    ///     The as-of banner: the past set against the current walk of the same question and scope. A capped side makes the
    ///     counts "at least" (<see cref="GraphAsOf.AtLeast" />); a focus no longer visible means everything was removed.
    /// </summary>
    private static async Task<GraphAsOf> CompareAsync(GraphRead read, WalkQuery query, IReadOnlyList<string> kinds,
        WalkSet then, EdgePage thenEdges,
        DateTimeOffset at, CancellationToken ct)
    {
        HashSet<long> nowNodes = [], nowEdges = [];
        var capped = then.NodesCapped || thenEdges.Total > thenEdges.Edges.Count;
        var start = await read.Graph.NodeAsync(query.Start, ct).ConfigureAwait(false);
        if (start is not null && read.Orgs.Contains(start.OrgId) &&
            (await read.Admit([start], ct).ConfigureAwait(false)).Contains(start.Id))
        {
            // the current walk judges an unresolved link by who names it now
            var now = await read.Graph.WalkAsync(query with { Admit = read.Admit }, ct).ConfigureAwait(false);
            nowNodes = [now.Start.Id, .. now.Nodes.Select(n => n.Node.Id)];
            var page = await EdgesAsync(read, now, kinds, null, ct).ConfigureAwait(false);
            nowEdges = [.. page.Edges.Select(e => e.Id)];
            capped |= now.NodesCapped || page.Total > page.Edges.Count;
        }

        HashSet<long> thenNodes = [then.Start.Id, .. then.Nodes.Select(n => n.Node.Id)];
        HashSet<long> thenEdgeIds = [.. thenEdges.Edges.Select(e => e.Id)];
        var instants = await read.Graph.ChangeInstantsAsync([.. thenNodes.Union(nowNodes)], read.Orgs, at,
            GraphAsOf.MaxInstants, ct, thenNodes, then.Start.Id).ConfigureAwait(false);
        return new GraphAsOf(at, nowNodes.Except(thenNodes).Count(), thenNodes.Except(nowNodes).Count(),
            nowEdges.Except(thenEdgeIds).Count(),
            thenEdgeIds.Except(nowEdges).Count(), capped, instants.Before, instants.After);
    }

    /// <summary>
    ///     At most 3 independent paths of at most 6 steps between two nodes (D158), and the other edges among their
    ///     nodes.
    /// </summary>
    public async Task<GraphPaths> GetGraphPathsAsync(string from, string to, IResolverContext context,
        CancellationToken ct, GraphScopeInput? scope = null)
    {
        var read = await GraphRead.OpenAsync(context, scope, ct, true).ConfigureAwait(false);
        var (a, b) = (ParseRef(from), ParseRef(to));
        var set = await read.Graph.PathsAsync(a, b, read.Orgs, ct, admit: read.Admit).ConfigureAwait(false);
        // the ends are re-read: an end that moved out of the scope since "does not exist"
        var endViews = new NodeView?[2];
        for (var i = 0; i < 2; i++)
        {
            var view = await read.Graph.NodeAsync(i == 0 ? a : b, ct).ConfigureAwait(false);
            if (view is null || !read.Orgs.Contains(view.OrgId) ||
                !(await read.Admit([view], ct).ConfigureAwait(false)).Contains(view.Id))
                throw new NotFoundException($"node {(i == 0 ? a : b)} does not exist");
            endViews[i] = view;
        }

        List<NodeView> views =
            [.. endViews.OfType<NodeView>().Concat(set.Paths.SelectMany(p => p.Nodes)).DistinctBy(v => v.Id)];
        var nodes = (await read.NodesAsync(views, ct).ConfigureAwait(false)).ToDictionary(n => n.View.Id);
        var orgOf = OrgsOf(views);
        return new GraphPaths(nodes[endViews[0]!.Id], nodes[endViews[1]!.Id],
            [
                .. set.Paths.Select(p => new GraphPath([.. p.Nodes.Select(n => nodes[n.Id])],
                    [.. p.Edges.Select(e => read.Edge(e, orgOf))]))
            ],
            [.. set.Others.Select(e => read.Edge(e, orgOf))], MaxSteps);
    }

    /// <summary>One node in the scope, as it is now; null when it is not a live node the scope sees.</summary>
    public Task<SiteGraphNode?> GetGraphNodeAsync([GraphQLName("ref")] string node, IResolverContext context,
        CancellationToken ct, GraphScopeInput? scope = null)
    {
        return NodeAsync(context, node, scope ?? new GraphScopeInput(), ct);
    }

    /// <summary>Nodes whose key ends with the text or whose label equals it, key matches first; at most 50 (D162).</summary>
    public async Task<GraphSearch> GetGraphSearchAsync(string text, IResolverContext context, CancellationToken ct,
        GraphScopeInput? scope = null)
    {
        GraphRead.EnsureOn(context);
        if (string.IsNullOrWhiteSpace(text))
            throw new RefusedException("a search needs a text");
        if (text.Length > MaxSearchText)
            throw new RefusedException($"a search text holds at most {MaxSearchText} characters");
        var read = await GraphRead.OpenAsync(context, scope, ct).ConfigureAwait(false);
        var keys = await read.SearchKeysAsync(ct).ConfigureAwait(false);
        var found = await read.Graph.FindNodesPageAsync(text, MaxSearch + 1, read.Orgs, read.Admit, ct, keys: keys)
            .ConfigureAwait(false);
        var nodes = await read.NodesAsync([.. found.Matches.Take(MaxSearch).Select(m => m.Node)], ct)
            .ConfigureAwait(false);
        // capped whenever the read stopped before the end: more than 50 admitted hits, or the page cap after a hit of its group
        return new GraphSearch(nodes, found.Matches.Count > MaxSearch || found.HasMore);
    }

    internal static async Task<SiteGraphNode?> NodeAsync(IResolverContext context, string node, GraphScopeInput scope,
        CancellationToken ct)
    {
        var read = await GraphRead.OpenAsync(context, scope, ct).ConfigureAwait(false);
        var view = await read.Graph.NodeAsync(ParseRef(node), ct).ConfigureAwait(false);
        if (view is null || !read.Orgs.Contains(view.OrgId) ||
            !(await read.Admit([view], ct).ConfigureAwait(false)).Contains(view.Id))
            return null;
        return (await read.NodesAsync([view], ct).ConfigureAwait(false))[0];
    }

    internal static async Task<GraphNodeEdgeConnection> NodeEdgesAsync(IResolverContext context, GraphScopeInput scope,
        NodeRef node, int? first,
        string? after, CancellationToken ct)
    {
        var read = await GraphRead.OpenAsync(context, scope, ct, true).ConfigureAwait(false);
        long? afterId = after is null ? null : TaskCursor.Decode<long>(EdgeCursor, after);
        var page = await read.Graph.NodeEdgesAsync(node, read.Orgs, afterId,
            TaskCursor.Take(first, MaxNodeEdges, MaxNodeEdges), ct, read.Admit,
            GraphMemory.Kinds).ConfigureAwait(false);
        var others = (await read.NodesAsync([.. page.Edges.Select(e => e.Other).DistinctBy(o => o.Id)], ct)
                .ConfigureAwait(false))
            .ToDictionary(n => n.View.Id);
        var self = await read.Graph.NodeAsync(node, ct).ConfigureAwait(false);
        var orgOf = OrgsOf([.. page.Edges.Select(e => e.Other), .. self is null ? [] : new[] { self }]);
        var edges = page.Edges.Select(e => new GraphNodeEdgeEdge(TaskCursor.Encode(EdgeCursor, e.Edge.Id),
            new GraphNodeEdge(read.Edge(e.Edge, orgOf), others[e.Other.Id], e.Outgoing))).ToList();
        return new GraphNodeEdgeConnection(page.Total,
            [
                .. page.ByKind.OrderBy(k => k.Key, StringComparer.Ordinal)
                    .Select(k => new GraphKindCount(k.Key, k.Value))
            ],
            edges, PageInfo.Forward(edges, e => e.Cursor, page.HasMore));
    }

    /// <summary><c>kind:key</c>; the key may hold colons.</summary>
    /// <exception cref="RefusedException">No kind or no key.</exception>
    internal static NodeRef ParseRef(string node)
    {
        var colon = node?.IndexOf(':', StringComparison.Ordinal) ?? -1;
        return colon > 0 && colon < node!.Length - 1
            ? new NodeRef(node[..colon], node[(colon + 1)..])
            : throw new RefusedException($"'{node}' is not a node (kind:key)");
    }

    private static WalkDirection Walk(GraphDirection d)
    {
        return d switch
        {
            GraphDirection.Out => WalkDirection.Out,
            GraphDirection.In => WalkDirection.In,
            _ => WalkDirection.Both
        };
    }

    private static Dictionary<NodeRef, long> OrgsOf(IEnumerable<NodeView> views)
    {
        var orgs = new Dictionary<NodeRef, long>();
        foreach (var v in views)
            orgs.TryAdd(v.Ref, v.OrgId);
        return orgs;
    }
}
