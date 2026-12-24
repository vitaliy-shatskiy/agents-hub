using AgentsHub.Graph.Domain;
using AgentsHub.Memory.Freshness;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory;

public sealed partial class MemoryService
{
    public async Task<IReadOnlyDictionary<long, DateTimeOffset>> AgedAsync(IReadOnlyCollection<long> factIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(factIds);
        var aged = new Dictionary<long, DateTimeOffset>();
        if (factIds.Count == 0)
            return aged;
        var ids = factIds.Distinct().ToList();
        var now = _time.GetUtcNow();
        // a stale fact already shows check: and costs no citation read
        var rows = await ReadAsync(async (db, c) => await (
                from f in db.Facts.AsNoTracking()
                where ids.Contains(f.Id) && f.ValidTo == null && !f.IsStale
                join u in db.FactUsages.AsNoTracking() on f.Id equals u.FactId into us
                from u in us.DefaultIfEmpty()
                orderby f.Id
                select new AgingRow(f.Id, f.Kind, f.CheckId, f.ExpiresAt, f.SourceChangedAt, f.ValidFrom, f.VerifiedAt,
                    u != null ? u.LastUsedAt : null,
                    u != null ? u.LastPushedAt : null))
            .ToListAsync(c).ConfigureAwait(false), ct).ConfigureAwait(false);
        var unused = new Dictionary<long, DateTimeOffset>();
        foreach (var r in rows)
            if (FactAging.Expired(r.ExpiresAt, now))
                aged[r.Id] = r.ExpiresAt!.Value;
            // a named fact changed: ages whatever cites or checks it, a standing one too; never spread
            else if (r.SourceChangedAt is { } changed)
                aged[r.Id] = changed;
            // a standing fact ages only by expiry; the unused period carries the fact's own spread, an expiry never does
            else if (r.CheckId is null && r.Kind != FactKinds.Standing
                                       && FactAging.LastUse(r.ValidFrom, r.VerifiedAt, r.LastUsedAt,
                                           r.LastPushedAt) is var last
                                       && _agingAfter + FactAging.Spread(r.Id, _agingSpreadDays) is var period &&
                                       FactAging.Unused(last, now, period))
                unused[r.Id] = last + period;
        // citations are read last, in one read, only for facts the clock already ages
        var cited = await CitingAsync(unused.Keys, ct).ConfigureAwait(false);
        foreach (var (id, since) in unused)
            if (!cited.Contains(id))
                aged[id] = since;
        return aged;
    }

    /// <summary>
    ///     The facts among <paramref name="factIds" /> with a live <c>cites</c> edge out of their graph node; none
    ///     without a graph.
    /// </summary>
    private async Task<HashSet<long>> CitingAsync(IReadOnlyCollection<long> factIds, CancellationToken ct)
    {
        if (_graph is null || factIds.Count == 0)
            return [];
        var keys = factIds.ToDictionary(id => new FactRef(id).ToString(), StringComparer.Ordinal);
        var citing = await _graph.WithEdgeOutAsync(NodeKinds.Fact, keys.Keys, EdgeKinds.Cites, ct)
            .ConfigureAwait(false);
        return [.. citing.Select(k => keys[k])];
    }

    private sealed record AgingRow(
        long Id,
        string? Kind,
        string? CheckId,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset? SourceChangedAt,
        DateTimeOffset ValidFrom,
        DateTimeOffset? VerifiedAt,
        DateTimeOffset? LastUsedAt,
        DateTimeOffset? LastPushedAt);
}