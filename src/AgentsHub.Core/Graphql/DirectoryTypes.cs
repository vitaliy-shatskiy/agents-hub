using AgentsHub.Memory;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using HotChocolate.Types.Relay;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Core.Graphql;

/// <summary>The switch screen's reads.</summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class DirectoryQueries
{
    /// <summary>
    ///     The configured roots and the hub's directories, personal organisations first, then the config's order; at most
    ///     200.
    /// </summary>
    public async Task<DirectoryList> GetMemoryDirectoriesAsync(IResolverContext context, CancellationToken ct)
    {
        var rows = await DirectoryRows.ReadAsync(context, ct).ConfigureAwait(false);
        var running = rows.FirstOrDefault(r => r.State == SiteDirectoryState.Switching);
        return new DirectoryList([.. rows.Select(r => new MemoryDirectoryNode(r))],
            rows.Count(r => r.State == SiteDirectoryState.Switched), rows.Count,
            running is null ? null : new MemoryDirectoryNode(running));
    }

    /// <summary>The directory's byte-for-byte comparison, cached until the next memory change (D151).</summary>
    /// <exception cref="NotFoundException">No such directory, or it is not imported.</exception>
    public async Task<DirectoryComparison> GetDirectoryComparisonAsync([ID("MemoryDirectory")] string id,
        [Service] DirectoryComparisons cache,
        [Service] HubReader reader, CardByIdLoader cards, IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(cards);
        var directories = MemoryReads.Service<IMemoryDirectories>(context.Services);
        var row = (await DirectoryRows.ReadAsync(context, ct).ConfigureAwait(false)).FirstOrDefault(r =>
                      string.Equals(r.Key, id, StringComparison.Ordinal))
                  ?? throw new NotFoundException($"memory directory {id} is not a configured root or a hub directory");
        var trip = await cache.TripAsync(row.Key, row.Path, directories, reader, ct).ConfigureAwait(false);
        MemoryCardNode? first = null;
        if (trip.Differences.Count > 0 && trip.Differences[0] is { } d)
        {
            var cardId = await reader.ReadAsync<MemoryDbContext, long?>(async (db, c) =>
                await db.Cards.Where(k => k.RealPath == d.Path).Select(k => (long?)k.Id).FirstOrDefaultAsync(c)
                    .ConfigureAwait(false), ct).ConfigureAwait(false);
            // the card as the directory's own scope sees it: its project's, else its organisation's
            var scope = row.ProjectId is { } p ? FactScope.FromKey($"p:{p}") : FactScope.FromKey($"o:{row.OrgId}");
            if (cardId is { } cid && await cards.LoadAsync(new ScopedCard(scope.Key, cid), ct).ConfigureAwait(false) is
                { } basic)
                first = new MemoryCardNode(basic, scope);
        }

        return new DirectoryComparison(row.Key, trip.IsClean, trip.Files, trip.Differences.Count, trip.Unreadable.Count,
        [
            .. trip.Differences.Select(x => x.Difference is { } diff ? $"{x.Path}:{diff.Line}: {diff.Reason}" : x.Path),
            .. trip.Unreadable.Select(u => $"{u} (could not be read)")
        ], first);
    }
}
