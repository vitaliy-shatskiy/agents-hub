using AgentsHub.Atlas;
using AgentsHub.Storage;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>The source checks of the scope's organisations, newest first, 50 a page; thin over <see cref="AtlasSourceChecks" /> (D111).</summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class AtlasCheckQueries
{
    public const int MaxChecks = AtlasSourceChecks.MaxPage;

    private const string Cursor = "ac";

    /// <summary>Named <c>atlasSourceVerdicts</c>: no query field is named for a check; this one only reads recorded results.</summary>
    public async Task<AtlasSourceCheckConnection> GetAtlasSourceVerdictsAsync(IResolverContext context,
        CancellationToken ct, GraphScopeInput? scope = null, int? first = null, string? after = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var graph = GraphRead.EnsureOn(context);
        var checks = context.Services.GetService<AtlasSourceChecks>() ??
                     throw new RefusedException("the Atlas is not enabled on this hub (Graph:Enabled)");
        long? beforeId = after is null ? null : TaskCursor.Decode<long>(Cursor, after);
        var input = scope ?? new GraphScopeInput();
        var (read, _) = await AtlasQueries.ScopeAsync(context.Services, graph, input.Project, input.Org, ct)
            .ConfigureAwait(false);
        var (items, hasMore) = await checks
            .PageAsync(read.Orgs, beforeId, TaskCursor.Take(first, MaxChecks, MaxChecks), ct).ConfigureAwait(false);
        var edges = items.Select(c => new AtlasSourceCheckEdge(TaskCursor.Encode(Cursor, c.Id),
            new SiteAtlasSourceCheck(SiteAtlasGeneration.TypedId("AtlasSourceCheck", c.Id), c.At,
                AtlasQueries.Id(c.View), c.Outcome, c.SourcesChanged, c.Reason, c.OrgId))).ToList();
        return new AtlasSourceCheckConnection(edges, PageInfo.Forward(edges, e => e.Cursor, hasMore));
    }
}
