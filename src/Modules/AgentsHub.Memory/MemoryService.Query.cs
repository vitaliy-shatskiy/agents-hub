using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory;

/// <summary>The site's fact reads: one pipeline (<see cref="Filtered"/>) for the list, the groups and the counts, so they never disagree.</summary>
public sealed partial class MemoryService
{
    private const int MaxSiteFirst = 100;

    /// <summary>
    ///     The facts whose text, why or how hold every term of <c>$query</c>: the site's text filter, composed with the
    ///     rest.
    /// </summary>
    private const string TextMatchSql =
        "SELECT * FROM mem_Fact WHERE Id IN (SELECT rowid FROM mem_FactFts WHERE mem_FactFts MATCH $query)";

    public async Task<FactSlice> QueryFactsAsync(FactFilter filter, FactOrder order, FactKey? after, int first,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (first is < 1 or > MaxSiteFirst)
            throw new RefusedException($"first {first} is outside 1..{MaxSiteFirst}");
        if (order == FactOrder.CardOrder && filter.CardId is null)
            throw new RefusedException("the card order needs a card");
        var scope = await ScopeAsync(filter.Scope, ct).ConfigureAwait(false);
        var overdue = _time.GetUtcNow() - _checkOverdue;
        return await ReadAsync(async (db, c) =>
        {
            var rows = Chips(Filtered(db, filter, scope, overdue), filter);
            rows = order switch
            {
                FactOrder.StaleFirst => StaleFirstAfter(rows, after)
                    .OrderBy(x => x.Group).ThenByDescending(x => x.F.IsStale).ThenByDescending(x => x.F.UpdatedAt)
                    .ThenByDescending(x => x.F.Id),
                FactOrder.CardOrder => CardOrderAfter(rows.Where(x => x.Ordinal != null), after).OrderBy(x => x.Ordinal)
                    .ThenBy(x => x.F.Id),
                _ => throw new RefusedException($"{order} is not a FactOrder")
            };
            var page = await rows.Take(first + 1).ToListAsync(c).ConfigureAwait(false);
            var more = page.Count > first;
            if (more)
                page.RemoveAt(page.Count - 1);
            return new FactSlice(await RowsAsync(db, scope, page, c).ConfigureAwait(false), more);
        }, ct).ConfigureAwait(false);
    }

    public async Task<FactCounts> CountFactsAsync(FactFilter filter, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var scope = await ScopeAsync(filter.Scope, ct).ConfigureAwait(false);
        var overdue = _time.GetUtcNow() - _checkOverdue;
        // one pass over every row the filter could show with its chips off; each count keeps the buckets of its own filter
        var all = filter with { IncludePersonal = true, IncludeRetired = true };
        var buckets = await ReadAsync<List<Bucket>>(async (db, c) => await Filtered(db, all, scope, overdue)
            .GroupBy(x => new
            { x.Group, x.F.IsStale, x.NeedsCheck, x.HasConflict, x.FileOwned, Retired = x.F.ValidTo != null })
            .Select(g => new Bucket
            {
                Group = g.Key.Group, Stale = g.Key.IsStale, NeedsCheck = g.Key.NeedsCheck,
                HasConflict = g.Key.HasConflict,
                FileOwned = g.Key.FileOwned, Retired = g.Key.Retired, Count = g.Count()
            })
            .ToListAsync(c).ConfigureAwait(false), ct).ConfigureAwait(false);

        int Sum(FactFilter f, FactGroup? group = null, bool retiredOnly = false)
        {
            return buckets
                .Where(b => Keeps(b, f) && (group is null || b.Group == (int)group) && (!retiredOnly || b.Retired))
                .Sum(b => b.Count);
        }

        var byGroup = Enum.GetValues<FactGroup>().ToDictionary(g => g, g => Sum(filter, g));
        return new FactCounts(byGroup.Values.Sum(), byGroup, Sum(filter with { StaleOnly = true }),
            Sum(filter with { NeedsCheckOnly = true }),
            Sum(filter with { ConflictsOnly = true }), Sum(filter with { FileOwnedOnly = true }),
            Sum(filter with { IncludePersonal = true }, FactGroup.Personal),
            Sum(filter with { IncludeRetired = true }, retiredOnly: true));
    }

    private static bool Keeps(Bucket b, FactFilter f)
    {
        return (f.IncludeRetired || !b.Retired) && (f.IncludePersonal || b.Group != (int)FactGroup.Personal) &&
               (!f.StaleOnly || b.Stale)
               && (!f.NeedsCheckOnly || b.NeedsCheck) && (!f.ConflictsOnly || b.HasConflict) &&
               (!f.FileOwnedOnly || b.FileOwned);
    }

    private static IQueryable<Ranked> Chips(IQueryable<Ranked> rows, FactFilter f)
    {
        if (!f.IncludeRetired)
            rows = rows.Where(x => x.F.ValidTo == null);
        if (!f.IncludePersonal)
            rows = rows.Where(x => x.Group != (int)FactGroup.Personal);
        if (f.StaleOnly)
            rows = rows.Where(x => x.F.IsStale);
        if (f.NeedsCheckOnly)
            rows = rows.Where(x => x.NeedsCheck);
        if (f.ConflictsOnly)
            rows = rows.Where(x => x.HasConflict);
        if (f.FileOwnedOnly)
            rows = rows.Where(x => x.FileOwned);
        return rows;
    }

    /// <summary>The facts the scope sees, narrowed by text, card and types, each with its group and flags.</summary>
    private static IQueryable<Ranked> Filtered(MemoryDbContext db, FactFilter f, BoundScope s, DateTimeOffset overdue)
    {
        var source = db.Facts.AsNoTracking();
        // a text of control characters only holds no word to match: no fact matches it
        if (f.Text is { } text && !string.IsNullOrWhiteSpace(text))
            source = FtsQuery(text) is { Length: > 0 } match
                ? db.Facts.FromSqlRaw(TextMatchSql, new SqliteParameter("$query", match)).AsNoTracking()
                : db.Facts.AsNoTracking().Where(_ => false);
        var facts = VisibleTo(db, source, s);
        if (f.Ids is { } named)
        {
            var only = named.Distinct().ToList();
            facts = facts.Where(x => only.Contains(x.Id));
        }

        if (f.Types is { Count: > 0 } types)
        {
            var only = types.Distinct().ToList();
            facts = facts.Where(x => only.Contains(x.Type));
        }

        var cardId = f.CardId;
        if (cardId is { } card)
            facts = facts.Where(x => db.CardFacts.Any(cf => cf.CardId == card && cf.FactId == x.Id && !cf.IsRemoved));

        var inCard = db.CardFacts.Where(cf => !cf.IsRemoved);
        var personal = s.Personal;
        var check = CheckMark;
        var checkLine = "\n" + CheckMark;
        // the file-owned rule of <c>CardOwnership.Of</c>: shown by some directory and not all of them flipped
        var fileCards = from v in db.CardVisibilities
                        join d in db.Directories on v.DirectoryId equals d.Id
                        where !v.IsRemoved && d.State != DirectoryState.Flipped
                        select v.CardId;
        var open = db.Conflicts.Where(x => x.ResolvedAt == null);
        var pid = s.ProjectId;
        var org = s.ProjectOrg;
        var ownShown = from cf in inCard
                       join v in db.CardVisibilities on cf.CardId equals v.CardId
                       join d in db.Directories on v.DirectoryId equals d.Id
                       where !v.IsRemoved && d.ProjectId == pid
                       select cf.FactId;
        var orgShown = from cf in inCard
                       join v in db.CardVisibilities on cf.CardId equals v.CardId
                       join d in db.Directories on v.DirectoryId equals d.Id
                       where !v.IsRemoved && d.ProjectId == null && d.OrgId == org
                       select cf.FactId;
        var inProject = pid != null;
        // only a card the scope sees makes a fact file-owned or names its conflict (D144)
        var siteCards = SiteCards(db, s);
        var openSeen = open.Where(k => siteCards.Contains(k.CardId));
        // one rule, in table order: out of a project all rows are own but personal facts of no project and no card; in a project own,
        // then those, then the organisation's, and the rest is the personal user or feedback cards a work project sees (D108)
        return facts.Select(x => new Ranked
        {
            F = x,
            Group = x.ProjectId == null && personal.Contains(x.OrgId) && !inCard.Any(cf => cf.FactId == x.Id)
                ? (int)FactGroup.Everywhere
                : !inProject || x.ProjectId == pid || (x.ProjectId == null && ownShown.Contains(x.Id))
                    ? (int)FactGroup.Own
                    : x.ProjectId == null && ((x.OrgId == org && !inCard.Any(cf => cf.FactId == x.Id)) ||
                                              orgShown.Contains(x.Id))
                        ? (int)FactGroup.Organisation
                        : (int)FactGroup.Personal,
            // D143: the registered check failed, never held, or has not held for the overdue time
            NeedsCheck = x.ValidTo == null && x.CheckId != null && ((x.IsStale && x.StaleReason != null
                                                                               && (x.StaleReason.StartsWith(check) ||
                                                                                   x.StaleReason
                                                                                       .Contains(checkLine))) ||
                                                                    x.CheckedAt == null || x.CheckedAt < overdue),
            FileOwned = inCard.Any(cf =>
                cf.FactId == x.Id && fileCards.Contains(cf.CardId) && siteCards.Contains(cf.CardId)),
            HasConflict = openSeen.Any(k => k.HubFactId == x.Id || k.FileFactId == x.Id),
            Ordinal = cardId == null
                ? 0
                : inCard.Where(cf => cf.CardId == cardId && cf.FactId == x.Id).Min(cf => (int?)cf.Ordinal)
        });
    }

    /// <summary>
    ///     The rows strictly after <paramref name="k" /> in the stale-first order, ending in the unique id: equal keys never
    ///     skip or
    ///     repeat a row.
    /// </summary>
    private static IQueryable<Ranked> StaleFirstAfter(IQueryable<Ranked> rows, FactKey? k)
    {
        if (k is null)
            return rows;
        var (group, stale, updated, id) = (k.Group, k.Stale, k.UpdatedAt, k.Id);
        return rows.Where(x => x.Group > group
                               || (x.Group == group && ((stale && !x.F.IsStale)
                                                        || (x.F.IsStale == stale && (x.F.UpdatedAt < updated ||
                                                            (x.F.UpdatedAt == updated && x.F.Id < id))))));
    }

    private static IQueryable<Ranked> CardOrderAfter(IQueryable<Ranked> rows, FactKey? k)
    {
        if (k is null)
            return rows;
        var (ordinal, id) = (k.Ordinal, k.Id);
        return rows.Where(x => x.Ordinal > ordinal || (x.Ordinal == ordinal && x.F.Id > id));
    }

    /// <summary>The page's rows with only the cards the scope sees.</summary>
    private static async Task<IReadOnlyList<FactRow>> RowsAsync(MemoryDbContext db, BoundScope s, List<Ranked> page,
        CancellationToken ct)
    {
        var ids = page.Select(x => x.F.Id).ToList();
        var site = SiteCards(db, s);
        var cards = (await (from cf in db.CardFacts
                            join card in db.Cards on cf.CardId equals card.Id
                            where ids.Contains(cf.FactId) && !cf.IsRemoved && site.Contains(card.Id)
                            select new { cf.FactId, card.Id, card.RealPath, card.Slug }).ToListAsync(ct).ConfigureAwait(false))
            .ToLookup(x => x.FactId);
        var owners = await CardOwnership.OfAsync(db, [.. cards.SelectMany(g => g.Select(x => x.Id))], ct)
            .ConfigureAwait(false);
        return
        [
            .. page.Select(x =>
            {
                var own = cards[x.F.Id].DistinctBy(c => c.Id).ToList();
                var fileOwned = own.Where(c => owners[c.Id] == CardOwner.File).Select(c => c.RealPath)
                    .Order(StringComparer.Ordinal).FirstOrDefault();
                return new FactRow(View(x.F, [.. own.Select(c => c.RealPath).Order(StringComparer.Ordinal)]),
                        (FactGroup)x.Group, x.NeedsCheck,
                        x.FileOwned, x.FileOwned ? fileOwned : null, x.HasConflict,
                        [.. own.Select(c => c.Slug).Distinct().Order(StringComparer.Ordinal)],
                        new FactKey(x.Group, x.F.IsStale, x.F.UpdatedAt, x.F.Id, x.Ordinal ?? 0))
                    { SiteCardIds = [.. own.Select(c => c.Id)] };
            })
        ];
    }

    /// <summary>A visible fact with what the site's list derives from it, computed in SQL.</summary>
    private sealed class Ranked
    {
        public Fact F { get; init; } = null!;
        public int Group { get; init; }
        public bool NeedsCheck { get; init; }
        public bool FileOwned { get; init; }
        public bool HasConflict { get; init; }
        public int? Ordinal { get; init; }
    }

    private sealed class Bucket
    {
        public int Group { get; init; }
        public bool Stale { get; init; }
        public bool NeedsCheck { get; init; }
        public bool HasConflict { get; init; }
        public bool FileOwned { get; init; }
        public bool Retired { get; init; }
        public int Count { get; init; }
    }
}