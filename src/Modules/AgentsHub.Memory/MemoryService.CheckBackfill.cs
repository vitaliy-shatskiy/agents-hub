using AgentsHub.Memory.Freshness;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory;

/// <summary>What the backfill found or did: live facts without a check, what each default check would get, skips by reason, and writes.</summary>
public sealed record CheckBackfill(
    bool Written,
    int Facts,
    int FileExists,
    int GitRefExists,
    IReadOnlyList<(string Reason, int Count)> Skipped,
    int Assigned);

public sealed partial class MemoryService
{
    /// <summary>Facts per write, so a large backfill does not hold the writer long.</summary>
    private const int BackfillBatch = 500;

    public async Task<CheckBackfill> BackfillChecksAsync(bool write, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (write && ctx.Agent != OwnerAgent)
            throw new RefusedException("only the owner gives the facts their default checks");
        if (_defaults is null)
            throw new RefusedException("default checks are off on this hub: no check registry");
        var facts = await ReadAsync(async (db, c) =>
        {
            var live = await db.Facts.AsNoTracking().Where(f => f.ValidTo == null && f.CheckId == null)
                .OrderBy(f => f.Id)
                .Select(f => new { f.Id, f.Text, f.Why, f.HowToApply, f.SourceKind, f.SourceRef }).ToListAsync(c)
                .ConfigureAwait(false);
            // a fact's card: the first live position's
            var cards = (await (from cf in db.CardFacts.AsNoTracking()
                                where !cf.IsRemoved
                                join k in db.Cards.AsNoTracking() on cf.CardId equals k.Id
                                orderby cf.FactId, cf.CardId
                                select new { cf.FactId, k.RealPath }).ToListAsync(c).ConfigureAwait(false))
                .GroupBy(x => x.FactId).ToDictionary(g => g.Key, g => g.First().RealPath);
            return live.Select(f => (f.Id, f.Text, f.Why, f.HowToApply,
                    Card: cards.GetValueOrDefault(f.Id) ?? (f.SourceKind == "card" ? f.SourceRef : null)))
                .ToList();
        }, ct).ConfigureAwait(false);

        // the proposals read the file system and may run git: outside every transaction
        var proposals = new List<(long Id, CheckProposal P)>(facts.Count);
        foreach (var f in facts)
            proposals.Add((f.Id,
                await _defaults.ProposeAsync(f.Text, f.Why, f.HowToApply, _defaults.RepoOf(f.Card), ct)
                    .ConfigureAwait(false)));
        var assign = proposals.Where(p => p.P.CheckId is not null).ToList();
        var skipped = proposals.Where(p => p.P.CheckId is null).GroupBy(p => p.P.Outcome, StringComparer.Ordinal)
            .Select(g => (Reason: g.Key, Count: g.Count())).OrderByDescending(x => x.Count)
            .ThenBy(x => x.Reason, StringComparer.Ordinal).ToList();
        var assigned = 0;
        if (write)
        {
            // no idempotency key on the batches: every batch after the first would get the first one's stored result; the write is idempotent
            // by content anyway
            var batchCtx = ctx with { IdempotencyKey = null };
            foreach (var batch in assign.Chunk(BackfillBatch))
                assigned += await WriteAsync(batchCtx, async (db, now, c) =>
                {
                    var byId = batch.ToDictionary(b => b.Id, b => b.P);
                    var ids = byId.Keys.ToList();
                    var rows = await db.Facts.Where(f => ids.Contains(f.Id) && f.ValidTo == null && f.CheckId == null)
                        .ToListAsync(c).ConfigureAwait(false);
                    // a check named, or a fact retired, since the read: left as it is now
                    foreach (var row in rows)
                        (row.CheckId, row.CheckArgs, row.CheckedAt, row.UpdatedAt) =
                            (byId[row.Id].CheckId, byId[row.Id].CheckArgs, null, now);
                    await db.SaveChangesAsync(c).ConfigureAwait(false);
                    return rows.Count;
                }, ct).ConfigureAwait(false);
        }

        return new CheckBackfill(write, facts.Count, assign.Count(p => p.P.CheckId == "file-exists"),
            assign.Count(p => p.P.CheckId == "git-ref-exists"),
            skipped, assigned);
    }
}