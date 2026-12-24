using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     Forward paging only: the site pages down a list. <see cref="HasPreviousPage" /> and
///     <see cref="StartCursor" />
///     complete Relay's connection contract: no list pages backward, so the former is always false.
/// </summary>
public sealed record PageInfo(bool HasNextPage, bool HasPreviousPage, string? StartCursor, string? EndCursor)
{
    /// <summary>A forward page: its first and last edge's cursors, null when it is empty.</summary>
    /// <param name="emptyEndCursor">
    ///     The end cursor of an empty page that has a next one (a scan that found no row it may show): where the next page
    ///     goes on, so the client is never left with "more" and no cursor.
    /// </param>
    [GraphQLIgnore]
    public static PageInfo Forward<TEdge>(IReadOnlyList<TEdge> edges, Func<TEdge, string> cursor, bool hasNextPage,
        string? emptyEndCursor = null)
    {
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(cursor);
        if (edges.Count == 0)
            return new PageInfo(hasNextPage, false, null, hasNextPage ? emptyEndCursor : null);
        return new PageInfo(hasNextPage, false, cursor(edges[0]), cursor(edges[^1]));
    }
}
