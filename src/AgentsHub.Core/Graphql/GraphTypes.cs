using System.Buffers.Text;
using System.Text;
using AgentsHub.Graph;
using AgentsHub.Storage;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>Neighbourhood follows every edge kind both ways (depth 1-3); Impact what depends on the focus (depth 1-4).</summary>
public enum GraphWalkMode
{
    Neighbourhood,
    Impact
}

public enum GraphDirection
{
    Both,
    Out,
    In
}

/// <summary>
///     The toolbar's scope (D161): nothing = "All projects" = the personal organisations only; a project; the org filter
///     (<c>WORK</c>, <c>PERSONAL</c>, or an organisation's name).
/// </summary>
public sealed record GraphScopeInput(string? Project = null, string? Org = null);

/// <param name="Retired">Visible to the scope but no longer live.</param>
public sealed record GraphFactState(bool Stale, bool Retired, string? StaleReason);

/// <summary>
///     A task node's UBT state, only where the task's own organisation is visible. <see cref="ColourSlot" />: null for an
///     unconfirmed project (D131).
/// </summary>
public sealed record GraphTaskState(string Code, string Title, string Status, string Project, int? ColourSlot);

/// <summary>
///     A graph node as the explorer shows it, a Relay node: its id is the global id of (scope, ref), so <c>node(id:)</c>
///     re-reads it with
///     the scope it was read in and the same checks.
/// </summary>
[Node]
[GraphQLName("GraphNode")]
public sealed class SiteGraphNode
{
    private readonly GraphScopeInput _scope;

    internal SiteGraphNode(GraphScopeInput scope, NodeView view, bool work, GraphFactState? fact, GraphTaskState? task)
    {
        _scope = scope;
        View = view;
        Work = work;
        Fact = fact;
        TaskState = task;
    }

    internal NodeView View { get; }

    /// <summary>(scope, ref); the node id is built from it.</summary>
    public string Id => GraphNodeId.Encode(_scope, View.Ref.ToString());

    /// <summary><c>kind:key</c>.</summary>
    public string Ref => View.Ref.ToString();

    public string Kind => View.Ref.Kind;
    public string Key => View.Ref.Key;
    public string Label => View.Label;

    /// <summary>The node's organisation is a work one.</summary>
    public bool Work { get; }

    public bool Unresolved => View.IsUnresolved;

    /// <summary>A fact node's freshness; null for any other node.</summary>
    public GraphFactState? Fact { get; }

    /// <summary>A task node's UBT state; null for any other node and for a task of an organisation the scope does not see.</summary>
    [GraphQLName("task")]
    public GraphTaskState? TaskState { get; }

    /// <summary>The node's edges in the scope, 100 per page by edge id, with their total and the count per kind.</summary>
    public Task<GraphNodeEdgeConnection> GetEdgesAsync(IResolverContext context, CancellationToken ct,
        int? first = GraphQueries.MaxNodeEdges,
        string? after = null)
    {
        return GraphQueries.NodeEdgesAsync(context, _scope, View.Ref, first, after, ct);
    }

    [NodeResolver]
    public static Task<SiteGraphNode?> GetAsync(string id, IResolverContext context, CancellationToken ct)
    {
        GraphRead.EnsureOn(context);
        var (scope, node) = GraphNodeId.Decode(id);
        return GraphQueries.NodeAsync(context, node, scope, ct);
    }
}

/// <summary>A graph node's id inside the Relay id: the scope's project and org and the ref, base64url.</summary>
internal static class GraphNodeId
{
    private const char Sep = '\u001f';

    public static string Encode(GraphScopeInput scope, string node)
    {
        return Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{scope.Project}{Sep}{scope.Org}{Sep}{node}"));
    }

    public static (GraphScopeInput Scope, string Node) Decode(string id)
    {
        var parts = Base64Url.IsValid(id) ? Encoding.UTF8.GetString(Base64Url.DecodeFromChars(id)).Split(Sep, 3) : [];
        if (parts.Length != 3)
            throw new NotFoundException("not a graph node id");
        return (new GraphScopeInput(parts[0].Length == 0 ? null : parts[0], parts[1].Length == 0 ? null : parts[1]),
            parts[2]);
    }
}

/// <param name="Work">The edge, or either end, is of a work organisation.</param>
[GraphQLName("GraphEdge")]
public sealed record SiteGraphEdge(
    [property: GraphQLType(typeof(NonNullType<IdType>))]
    string Id,
    string From,
    string To,
    string Kind,
    string Origin,
    string? SourcePath,
    double Confidence,
    bool Work);

public sealed record GraphWalkRule(string Kind, GraphDirection Direction);

/// <summary>
///     A walk: the focus (also first among <see cref="Nodes" />), at most 1,000 more nodes nearest first, the edges among
///     them (at
///     most 4,000, the walk's own steps first) and their total; every set and count holds only what the scope sees.
/// </summary>
/// <param name="AsOf">With <c>asOf</c>: how the picture differs from now; null otherwise.</param>
public sealed record GraphWalk(
    SiteGraphNode Focus,
    IReadOnlyList<SiteGraphNode> Nodes,
    IReadOnlyList<SiteGraphEdge> Edges,
    IReadOnlyList<GraphWalkRule> Rules,
    bool NodesCapped,
    int EdgesTotal,
    bool EdgesCapped,
    DateTimeOffset ReadAt,
    GraphAsOf? AsOf = null);

/// <summary>
///     A walk read as of <see cref="At" /> (D154): the nodes and edges added and removed since (the as-of set against the
///     current walk
///     of the same question, in the same scope), and the instants the graph around both changed, at most 20 each way,
///     nearest first.
/// </summary>
/// <param name="AtLeast">
///     The walk then or now was cut to its cap (1,000 nodes, 4,000 edges): the counts compare the two cut sets, so they
///     are at least, not exact (the banner says so).
/// </param>
public sealed record GraphAsOf(
    DateTimeOffset At,
    int AddedNodes,
    int RemovedNodes,
    int AddedEdges,
    int RemovedEdges,
    bool AtLeast,
    IReadOnlyList<DateTimeOffset> Before,
    IReadOnlyList<DateTimeOffset> After)
{
    internal const int MaxInstants = 20;
}

public sealed record GraphPath(IReadOnlyList<SiteGraphNode> Nodes, IReadOnlyList<SiteGraphEdge> Edges);

public sealed record GraphPaths(
    SiteGraphNode From,
    SiteGraphNode To,
    IReadOnlyList<GraphPath> Paths,
    IReadOnlyList<SiteGraphEdge> Others,
    int MaxSteps);

/// <param name="Capped">More admitted matches than the 50 listed (D162).</param>
public sealed record GraphSearch(IReadOnlyList<SiteGraphNode> Nodes, bool Capped);

public sealed record GraphNodeEdge(SiteGraphEdge Edge, SiteGraphNode Other, bool Outgoing);

public sealed record GraphNodeEdgeEdge(string Cursor, GraphNodeEdge Node);

public sealed record GraphKindCount(string Kind, int Count);

public sealed record GraphNodeEdgeConnection(
    int Total,
    IReadOnlyList<GraphKindCount> ByKind,
    IReadOnlyList<GraphNodeEdgeEdge> Edges,
    PageInfo PageInfo);