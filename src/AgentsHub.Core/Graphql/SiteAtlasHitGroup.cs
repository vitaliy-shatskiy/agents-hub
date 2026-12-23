using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>A view's search hits: its first 6 and how many it has in all (D162).</summary>
[GraphQLName("AtlasHitGroup")]
public sealed record SiteAtlasHitGroup(AtlasViewId View, int Total, IReadOnlyList<SiteAtlasNode> Hits);
