using AgentsHub.Graph;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>Where the Graph page starts before a node is chosen.</summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class GraphStartQueries
{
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
        var found = await StartNodes.FindAsync(
                (kind, below, c) => read.Graph.NewestNodesAsync(kind, read.Orgs, below, StartNodes.PageSize, c),
                async (page, c) =>
                {
                    var admitted = await read.Admit(page, c).ConfigureAwait(false);
                    // a text that cites a task id makes a task node, whether the task exists or not
                    return await read.WithoutMissingTasksAsync([.. page.Where(n => admitted.Contains(n.Id))], c)
                        .ConfigureAwait(false);
                }, ct)
            .ConfigureAwait(false);
        return await read.NodesAsync(found, ct).ConfigureAwait(false);
    }
}
