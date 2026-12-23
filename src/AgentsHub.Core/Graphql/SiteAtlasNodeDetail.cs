using HotChocolate;
using HotChocolate.Resolvers;

namespace AgentsHub.Core.Graphql;

/// <summary>A node of a view with its edges of the view, a keyset connection of 100 per page by edge id.</summary>
[GraphQLName("AtlasNodeDetail")]
public sealed class SiteAtlasNodeDetail
{
    internal SiteAtlasNodeDetail(SiteAtlasNode node, AtlasNodeRead read, GraphNodeEdgeConnection firstPage,
        DateTimeOffset? asOf)
    {
        Node = node;
        AsOf = asOf;
        Read = read;
        FirstPage = firstPage;
    }

    public SiteAtlasNode Node { get; }

    /// <summary>
    ///     The instant read (D170: an instant inside a run is read at its end), the far ends of the edges too; null for
    ///     now.
    /// </summary>
    public DateTimeOffset? AsOf { get; }

    internal AtlasNodeRead Read { get; }

    internal GraphNodeEdgeConnection FirstPage { get; }

    /// <summary>The node's edges of the view in the same scope and at the same instant, by edge id.</summary>
    public Task<GraphNodeEdgeConnection> GetEdgesAsync(IResolverContext context, CancellationToken ct,
        int? first = AtlasQueries.MaxNodeEdges, string? after = null)
    {
        return AtlasQueries.NodeEdgesAsync(context, this, first, after, ct);
    }
}
