namespace AgentsHub.Graph;

/// <summary>The nodes the Graph page starts with before one is chosen.</summary>
public static class StartNodes
{
    public const int MaxNodes = 6;

    /// <summary>Nodes read and admitted at a time: the first page nearly always fills the list.</summary>
    public const int PageSize = 100;

    /// <summary>Pages read of one kind at most: a kind whose newest nodes are all refused does not read the whole table.</summary>
    public const int MaxPagesPerKind = 20;

    /// <summary>
    /// The kinds a person knows by name first. A kind is read only when the ones before it did not fill the list, so
    /// a hub with linked tasks reads its task nodes alone.
    /// </summary>
    private static IReadOnlyList<string> Kinds { get; } =
    [
        .. new[] { Domain.NodeKinds.Task, Domain.NodeKinds.Fact, Domain.NodeKinds.Card, Domain.NodeKinds.File }
            .Union(Domain.NodeKinds.All.Order(StringComparer.Ordinal), StringComparer.Ordinal)
    ];

    /// <summary>At most <see cref="MaxNodes" /> nodes the caller may see, tasks before other kinds and the newest first.</summary>
    /// <param name="newestPage">
    /// At most <see cref="PageSize" /> nodes of a kind, newest first, all below an id when one is given.
    /// </param>
    /// <param name="seen">The nodes of a page the caller may see, in the page's order.</param>
    /// <param name="ct">Ends the search.</param>
    public static async Task<IReadOnlyList<NodeView>> FindAsync(
        Func<string, long?, CancellationToken, Task<IReadOnlyList<NodeView>>> newestPage,
        Func<IReadOnlyList<NodeView>, CancellationToken, Task<IReadOnlyList<NodeView>>> seen, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(newestPage);
        ArgumentNullException.ThrowIfNull(seen);
        var found = new List<NodeView>();
        foreach (var kind in Kinds)
        {
            long? below = null;
            for (var pages = 0; pages < MaxPagesPerKind; pages++)
            {
                var page = await newestPage(kind, below, ct).ConfigureAwait(false);
                if (page.Count == 0)
                    break;
                found.AddRange((await seen(page, ct).ConfigureAwait(false)).Take(MaxNodes - found.Count));
                if (found.Count == MaxNodes)
                    return found;
                if (page.Count < PageSize)
                    break;
                below = page[^1].Id;
            }
        }

        return found;
    }
}
