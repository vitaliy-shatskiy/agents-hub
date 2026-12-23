using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A view's raw set (D167): at most 2,000 nodes and 6,000 edges, <c>edgesTotal</c> counted before the cuts;
///     <c>asOf</c> the instant
///     read (D170: an instant inside a run is read at its end), null for now. As of an instant, a node's
///     <c>projectKeys</c> and <c>offSwitch</c>
///     are still today's: the repositories registered now and this hub's feature switches now.
/// </summary>
[GraphQLName("AtlasSet")]
public sealed record SiteAtlasSet(
    AtlasViewId View,
    IReadOnlyList<SiteAtlasNode> Nodes,
    IReadOnlyList<SiteAtlasEdge> Edges,
    bool NodesCapped,
    bool EdgesCapped,
    int EdgesTotal,
    bool AttrsCapped,
    SiteAtlasGeneration? Generation,
    DateTimeOffset? AsOf,
    DateTimeOffset ReadAt);
