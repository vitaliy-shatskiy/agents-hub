using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>Where the Graph page starts before a node is chosen.</summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class GraphStartQueries
{
    public const int MaxNodes = 6;

    /// <summary>Nodes read and admitted at a time: the first page nearly always fills the list.</summary>
    private const int PageSize = 100;

    /// <summary>Pages read of one kind at most: a kind whose newest nodes are all refused does not read the whole table.</summary>
    private const int MaxPagesPerKind = 20;

    /// <summary>
    ///     The kinds a person knows by name first. A kind is read only when the ones before it did not fill the list, so
    ///     a hub with linked tasks reads its task nodes alone.
    /// </summary>
    private static IReadOnlyList<string> Kinds { get; } =
    [
        .. new[] { NodeKinds.Task, NodeKinds.Fact, NodeKinds.Card, NodeKinds.File }
            .Union(NodeKinds.All.Order(StringComparer.Ordinal), StringComparer.Ordinal)
    ];

    /// <summary>
    ///     At most 6 nodes the scope sees, tasks before other kinds and the newest first; empty when the graph holds
    ///     nothing there, null on a hub with Graph off.
    /// </summary>
    public async Task<IReadOnlyList<SiteGraphNode>?> GetGraphStartAsync(IResolverContext context,
        CancellationToken ct, GraphScopeInput? scope = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Services.GetService<IGraphService>() is null)
            return null;
        var read = await GraphRead.OpenAsync(context, scope, ct).ConfigureAwait(false);
        var found = new List<NodeView>();
        foreach (var kind in Kinds)
        {
            long? below = null;
            for (var pages = 0; pages < MaxPagesPerKind; pages++)
            {
                var page = await read.Graph.NewestNodesAsync(kind, read.Orgs, below, PageSize, ct).ConfigureAwait(false);
                if (page.Count == 0)
                    break;
                var admitted = await read.Admit(page, ct).ConfigureAwait(false);
                // a text that cites a task id makes a task node, whether the task exists or not
                var shown = await read.WithoutMissingTasksAsync([.. page.Where(n => admitted.Contains(n.Id))], ct)
                    .ConfigureAwait(false);
                found.AddRange(shown.Take(MaxNodes - found.Count));
                if (found.Count == MaxNodes)
                    return await read.NodesAsync(found, ct).ConfigureAwait(false);
                if (page.Count < PageSize)
                    break;
                below = page[^1].Id;
            }
        }

        return await read.NodesAsync(found, ct).ConfigureAwait(false);
    }
}
