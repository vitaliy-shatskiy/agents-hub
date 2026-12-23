namespace AgentsHub.Graph;

public sealed record WalkRule(string Kind, WalkDirection Direction);

/// <summary>The ids of nodes the caller's scope may see. Fails closed: only what it knows to be visible.</summary>
public delegate Task<IReadOnlySet<long>> AdmitNodes(IReadOnlyList<NodeView> nodes, CancellationToken ct);

/// <summary>An explorer walk.</summary>
/// <param name="Depth">1 to 4.</param>
/// <param name="Rules">Kinds walked and their direction; null = every kind both ways, an empty list is refused.</param>
/// <param name="Orgs">The start, every edge and every reached node must be of one of these.</param>
/// <param name="NodeLimit">1 to 1,000 nodes besides the start, nearest first.</param>
/// <param name="Admit">Applied before the limit: a refused node takes no slot and is never walked through; null =
///     all.</param>
public sealed record WalkQuery(
    NodeRef Start,
    int Depth,
    IReadOnlyList<WalkRule>? Rules,
    IReadOnlyCollection<long> Orgs,
    int NodeLimit,
    AdmitNodes? Admit = null);

/// <summary>A reached node: its fewest hops and the edge of its step.</summary>
public sealed record WalkNodeView(NodeView Node, int Hops, long ViaEdgeId);

/// <param name="NodesCapped">True only when the limit left out a node the scope sees.</param>
public sealed record WalkSet(NodeView Start, IReadOnlyList<WalkNodeView> Nodes, bool NodesCapped);

public sealed record EdgeView(
    long Id,
    NodeRef From,
    NodeRef To,
    string Kind,
    string Origin,
    string? SourcePath,
    double Confidence,
    long OrgId);

/// <param name="Total">Live edges among the set matching the scope and kinds, counted in the store.</param>
public sealed record EdgePage(IReadOnlyList<EdgeView> Edges, int Total);

public sealed record GraphPathView(IReadOnlyList<NodeView> Nodes, IReadOnlyList<EdgeView> Edges);

/// <param name="Others">Live edges among the paths' nodes that no path uses (at most 200).</param>
public sealed record GraphPathSet(IReadOnlyList<GraphPathView> Paths, IReadOnlyList<EdgeView> Others);

public sealed record NodeEdge(EdgeView Edge, NodeView Other, bool Outgoing);

/// <summary>The instants the graph around a set changed, nearest first each way.</summary>
public sealed record ChangeInstants(IReadOnlyList<DateTimeOffset> Before, IReadOnlyList<DateTimeOffset> After);

/// <summary>A page of a node's edges by edge id; Total and ByKind count all of them.</summary>
public sealed record NodeEdgePage(
    IReadOnlyList<NodeEdge> Edges,
    int Total,
    IReadOnlyDictionary<string, int> ByKind,
    bool HasMore);