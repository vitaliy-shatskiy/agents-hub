using AgentsHub.Memory;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>The fact changes the scope sees, newest first, 50 per page; thin over <see cref="IMemoryService.FactActivityAsync" /> (D111).</summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class FactActivityQueries
{
    public const int MaxFactActivity = 50;

    private const string Cursor = "fa";

    /// <summary>
    ///     Fact changes of the scope (new, a new wording, superseded, retired, stale, verified, edited), newest first. A fact
    ///     outside the scope is never a row; refused on a hub with Memory off (D148).
    /// </summary>
    public async Task<FactActivityConnection> GetFactActivityAsync(FactScopeInput scope, IResolverContext context,
        CancellationToken ct, int? first = MaxFactActivity, string? after = null)
    {
        var memory = MemoryReads.Memory(context);
        var resolved = await FactScope.OfAsync(scope, context, ct).ConfigureAwait(false);
        long? before = after is null ? null : TaskCursor.Decode<long>(Cursor, after);
        var page = await memory.FactActivityAsync(resolved.Scope, before,
            TaskCursor.Take(first, MaxFactActivity, MaxFactActivity), ct).ConfigureAwait(false);
        // a stale reason names its sources: unseen cards and files are redacted, as on the fact's page (V3)
        var site = page.Changes.Any(c => c.StaleReason is not null)
            ? await SiteScopes.OfAsync(resolved, context, ct).ConfigureAwait(false)
            : null;
        var edges = page.Changes.Select(c => new FactActivityEdge(TaskCursor.Encode(Cursor, c.Seq),
            new FactActivityItem(c, site is null ? _ => null : site.ReasonText))).ToList();
        return new FactActivityConnection(edges, PageInfo.Forward(edges, e => e.Cursor, page.More,
            page.ScannedTo is { } scanned ? TaskCursor.Encode(Cursor, scanned) : null));
    }
}
