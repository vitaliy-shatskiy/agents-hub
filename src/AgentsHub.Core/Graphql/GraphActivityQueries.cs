using AgentsHub.Graph;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The edges added and removed by hand in the scope, newest first, 50 per page; thin over
///     <see cref="IGraphService.HandEdgeActivityAsync" /> (D111), scoped like a graph read (<see cref="GraphRead" />).
/// </summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class GraphActivityQueries
{
    public const int MaxGraphActivity = 50;

    private const string Cursor = "ga";

    public async Task<GraphActivityConnection> GetGraphActivityAsync(IResolverContext context, CancellationToken ct,
        GraphScopeInput? scope = null, int? first = MaxGraphActivity, string? after = null)
    {
        GraphRead.EnsureOn(context);
        long? before = after is null ? null : TaskCursor.Decode<long>(Cursor, after);
        var read = await GraphRead.OpenAsync(context, scope, ct).ConfigureAwait(false);
        var page = await read.Graph.HandEdgeActivityAsync(read.Orgs, read.Admit, before,
            TaskCursor.Take(first, MaxGraphActivity, MaxGraphActivity), ct).ConfigureAwait(false);
        var edges = page.Items.Select(i => new GraphActivityEdge(TaskCursor.Encode(Cursor, i.Seq),
            new GraphActivityItem(i))).ToList();
        return new GraphActivityConnection(edges, PageInfo.Forward(edges, e => e.Cursor, page.More,
            page.ScannedTo is { } scanned ? TaskCursor.Encode(Cursor, scanned) : null));
    }
}
