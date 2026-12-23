using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Ubt;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory;

/// <summary>The cards a scope sees on the site (architecture 8.1), in SQL: the one form every site card read composes.</summary>
public sealed partial class MemoryService
{
    public async Task<IReadOnlyList<long>> SiteCardsAsync(IReadOnlyCollection<long>? cardIds, OrgScope scope,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var bound = await ScopeAsync(scope, ct).ConfigureAwait(false);
        if (cardIds is { Count: 0 })
            return [];
        var ids = cardIds?.Distinct().ToList();
        return await ReadAsync<IReadOnlyList<long>>(async (db, c) =>
        {
            var seen = SiteCards(db, bound);
            if (ids is not null)
                seen = seen.Where(id => ids.Contains(id));
            return await seen.OrderBy(id => id).ToListAsync(c).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<SiteCardSet> SiteCardSetAsync(OrgScope scope, IReadOnlyList<OrgView> orgs,
        IReadOnlyList<ProjectView> projects, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(orgs);
        ArgumentNullException.ThrowIfNull(projects);
        var bound = Bind(scope, orgs, projects);
        return await ReadAsync(async (db, c) =>
        {
            var seen = await SiteCards(db, bound).OrderBy(id => id).ToListAsync(c).ConfigureAwait(false);
            var paths = await db.Cards.Select(k => new { k.Id, k.RealPath }).ToListAsync(c).ConfigureAwait(false);
            return new SiteCardSet(seen, [.. paths.Select(k => (k.Id, k.RealPath))]);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Cards a directory of the scope shows and whose every position, live or closed, is a fact the scope sees.</summary>
    private static IQueryable<long> SiteCards(MemoryDbContext db, BoundScope s)
    {
        var shown = from v in db.CardVisibilities
                    join d in db.Directories on v.DirectoryId equals d.Id
                    join k in db.Cards on v.CardId equals k.Id
                    where !v.IsRemoved
                    select new { v.CardId, d.OrgId, d.ProjectId, k.Type };
        IQueryable<long> owned;
        if (s.ProjectId is { } pid)
        {
            var (org, personal) = (s.ProjectOrg, s.Personal);
            owned = shown.Where(x => x.ProjectId == pid || (x.ProjectId == null && x.OrgId == org)
                                                        || (personal.Contains(x.OrgId) && (x.Type == FactType.User ||
                                                            x.Type == FactType.Feedback))).Select(x => x.CardId);
        }
        else
        {
            var orgs = s.Orgs;
            owned = shown.Where(x => orgs.Contains(x.OrgId)).Select(x => x.CardId);
        }

        var visible = VisibleTo(db, db.Facts, s).Select(f => f.Id);
        return db.Cards.Where(k =>
                owned.Contains(k.Id) &&
                !db.CardFacts.Any(cf => cf.CardId == k.Id && !cf.IsRemoved && !visible.Contains(cf.FactId)))
            .Select(k => k.Id);
    }
}

/// <summary>
///     What <see cref="IMemoryService.SiteCardSetAsync" /> reads: the ids of the cards the scope sees, ascending, and
///     the real path of every card.
/// </summary>
public sealed record SiteCardSet(IReadOnlyList<long> Seen, IReadOnlyList<(long Id, string RealPath)> Paths);