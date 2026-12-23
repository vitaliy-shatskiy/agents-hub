using AgentsHub.Memory;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Search;
using AgentsHub.Storage;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using HotChocolate.Types.Relay;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The site's memory reads, thin over the Memory module (D111). Every field but <c>memoryEnabled</c> is refused with
///     Memory off (D148) and reads in the request's scope (D144): nothing outside it is a row, an id or a count.
/// </summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class MemoryQueries
{
    public const int MaxFirst = 100, MaxChanged = 200, MaxConflicts = 50, MaxUnresolved = 200, MaxSimilar = 100;

    /// <summary>Changed-fact reads one answer makes at most before it stops short of <c>untilSeq</c>.</summary>
    private const int MaxChangedReads = 20;

    /// <summary>False on a hub with Memory off: the Facts place shows its empty state (D148).</summary>
    public bool GetMemoryEnabled(IResolverContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Services.GetService<IMemoryService>() is not null;
    }

    /// <summary>The facts the filter keeps, stale first (or in the card's order), keyset-paged: 100 per page at most.</summary>
    public async Task<FactConnection> GetFactsAsync(FactFilterInput filter, IResolverContext context,
        CancellationToken ct,
        FactOrder orderBy = FactOrder.StaleFirst, int? first = MaxFirst, string? after = null)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var memory = MemoryReads.Memory(context);
        var key = after is null ? null : MemoryCursor.Key(orderBy, after);
        var scope = await FactScope.OfAsync(filter.Scope, context, ct).ConfigureAwait(false);
        await CardInScopeAsync(filter, scope, context, ct).ConfigureAwait(false);
        var f = filter.ToFilter(scope);
        var slice = await memory.QueryFactsAsync(f, orderBy, key, TaskCursor.Take(first, MaxFirst, MaxFirst), ct)
            .ConfigureAwait(false);
        var edges = slice.Rows.Select(r =>
                new FactEdge(MemoryCursor.Of(orderBy, r.Key), new FactNode(r, scope), r.Group, FactOrderKey.Of(r.Key)))
            .ToList();
        return new FactConnection(edges, PageInfo.Forward(edges, e => e.Cursor, slice.HasMore), f);
    }

    /// <summary>The footer's total, its groups and each chip's count, from the rows <c>facts</c> pages through.</summary>
    public async Task<SiteFactCounts> GetFactCountsAsync(FactFilterInput filter, IResolverContext context,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var memory = MemoryReads.Memory(context);
        var scope = await FactScope.OfAsync(filter.Scope, context, ct).ConfigureAwait(false);
        await CardInScopeAsync(filter, scope, context, ct).ConfigureAwait(false);
        return SiteFactCounts.Of(await memory.CountFactsAsync(filter.ToFilter(scope), ct).ConfigureAwait(false));
    }

    /// <summary>
    ///     A fact by its display id as the scope sees it; null outside the scope (no text, no organisation) or when there
    ///     is none.
    /// </summary>
    public async Task<FactNode?> GetFactAsync(string displayId, FactScopeInput scope, FactRowLoader rows,
        IResolverContext context, CancellationToken ct)
    {
        MemoryReads.Memory(context);
        var resolved = await FactScope.OfAsync(scope, context, ct).ConfigureAwait(false);
        return FactRef.TryParse(displayId, out var r)
            ? await MemoryShapes.FactAsync(rows, resolved, r.Id, ct).ConfigureAwait(false)
            : null;
    }

    /// <summary>The cards the scope sees, by slug; at most 500, with the total.</summary>
    public async Task<MemoryCardList> GetMemoryCardsAsync(FactScopeInput scope, IResolverContext context,
        CancellationToken ct)
    {
        var cards = MemoryReads.Service<IMemoryCards>(context.Services);
        var resolved = await FactScope.OfAsync(scope, context, ct).ConfigureAwait(false);
        var (items, total) = await cards.CardsAsync(resolved.Scope, ct).ConfigureAwait(false);
        MemoryRequest.Of(context).Seed(resolved, items);
        return new MemoryCardList([.. items.Select(c => new MemoryCardNode(Basic(c), resolved, c))], total);
    }

    /// <summary>One card's file the scope sees, byte for byte, beside the hub's rendering.</summary>
    /// <exception cref="NotFoundException">No such card, or the scope does not see it.</exception>
    public async Task<CardFile> GetCardFileAsync([ID("MemoryCard")] long card, FactScopeInput scope, FactRowLoader rows,
        CardByIdLoader cardsById,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(cardsById);
        var cards = MemoryReads.Service<IMemoryCards>(context.Services);
        var resolved = await FactScope.OfAsync(scope, context, ct).ConfigureAwait(false);
        // the one card only, never the tree's whole listing (a file read per listed card)
        var v = await cards.CardFileAsync(card, resolved.Scope, ct).ConfigureAwait(false);
        var basic = await cardsById.LoadAsync(new ScopedCard(resolved.Key, card), ct).ConfigureAwait(false)
                    ?? throw new NotFoundException($"memory card {card} does not exist or this scope does not see it");
        // a span of a fact the scope does not see is left out (the fact is never sent)
        var facts = await rows.LoadAsync([.. v.Spans.Select(s => new ScopedFact(resolved.Key, s.FactId))], ct)
            .ConfigureAwait(false);
        var spans = v.Spans.Zip(facts).Where(x => x.Second is not null)
            .Select(x => new SiteFactSpan(new FactNode(x.Second!, resolved), x.First.FirstLine, x.First.LastLine))
            .ToList();
        // the counts of the tree's listing for this card: its distinct live facts the scope sees, the stale ones, and the byte comparison
        var live = facts.OfType<FactRow>().Where(r => r.Fact.ValidTo is null).DistinctBy(r => r.Fact.Id).ToList();
        var node = new MemoryCardNode(basic, resolved,
            stats: new CardStats(live.Count, live.Count(r => r.Fact.IsStale), !v.Equal));
        return new CardFile(node, v.Bytes is { } b ? Convert.ToBase64String(b) : null, v.Sha256, v.Size, v.TooLarge,
            v.Missing, v.Unreadable, v.HasBom,
            v.LineEnding, v.EndsWithNewline, v.Name, v.Type, v.Description, v.Rendered, v.Equal,
            v.FirstDifference is { } d ? new RoundTripDiff(d.Line, d.Expected, d.Actual, d.Reason) : null, spans);
    }

    /// <summary>
    ///     The open back-flow conflicts the scope sees, newest first; at most 50: those on a card it sees that name a fact it
    ///     sees,
    ///     and the notices (no fact on either side) of the cards it sees. Read from the open conflicts, never from the tree's
    ///     capped card listing.
    /// </summary>
    public async Task<IReadOnlyList<FactConflictNode>> GetMemoryConflictsAsync(FactScopeInput scope,
        [Service] HubReader reader, CardByIdLoader cardsById,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(cardsById);
        var memory = MemoryReads.Memory(context);
        var resolved = await FactScope.OfAsync(scope, context, ct).ConfigureAwait(false);
        var open = await reader.ReadAsync<MemoryDbContext, List<FileConflict>>(async (db, c) => await db.Conflicts
            .Where(k => k.ResolvedAt == null).ToListAsync(c).ConfigureAwait(false), ct).ConfigureAwait(false);
        var sides = open.SelectMany(k => new[] { k.HubFactId, k.FileFactId }).OfType<long>().Distinct().ToList();
        var visible = new HashSet<long>();
        foreach (var chunk in sides.Chunk(CardReads.VisibleBatch))
            visible.UnionWith(await memory.VisibleFactsAsync(chunk, resolved.Scope, ct).ConfigureAwait(false));
        var named = open.Where(k => (k.HubFactId is null && k.FileFactId is null)
                                    || (k.HubFactId is { } h && visible.Contains(h)) ||
                                    (k.FileFactId is { } f && visible.Contains(f))).ToList();
        // FactConflict.card is non-null, so a conflict on a card the scope does not see is no row
        var cardIds = named.Select(k => k.CardId).Distinct().ToList();
        var loaded = await cardsById.LoadAsync([.. cardIds.Select(id => new ScopedCard(resolved.Key, id))], ct)
            .ConfigureAwait(false);
        var seenCards = cardIds.Zip(loaded).Where(x => x.Second is not null).ToDictionary(x => x.First, x => x.Second!);
        return
        [
            .. named.Where(k => seenCards.ContainsKey(k.CardId))
                .OrderByDescending(k => k.DetectedAt).ThenByDescending(k => k.Id).Take(MaxConflicts)
                .Select(k => new FactConflictNode(k, resolved, seenCards[k.CardId]))
        ];
    }

    /// <summary>
    ///     The facts of the scope whose change-log rows lie in (<paramref name="afterSeq" />, <paramref name="untilSeq" />],
    ///     at most 200
    ///     (else truncated: refetch), each with whether it matches <paramref name="filter" /> now, its group and its key in
    ///     the list. The ids are
    ///     filtered by the scope before anything is loaded or counted: a fact outside it is never a row or an id; an answer
    ///     that stops short
    ///     of <paramref name="untilSeq" /> for any reason is truncated.
    /// </summary>
    public async Task<ChangedFacts> GetChangedFactsAsync(long afterSeq, long untilSeq, FactFilterInput filter,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var memory = MemoryReads.Memory(context);
        if (untilSeq < afterSeq)
            throw new RefusedException($"untilSeq {untilSeq} is before afterSeq {afterSeq}");
        var scope = await FactScope.OfAsync(filter.Scope, context, ct).ConfigureAwait(false);
        await CardInScopeAsync(filter, scope, context, ct).ConfigureAwait(false);
        var visible = new SortedSet<long>();
        var covered = afterSeq;
        for (var read = 0; read < MaxChangedReads && covered < untilSeq; read++)
        {
            var changed = await memory.ChangedFactIdsAsync(covered, untilSeq, MaxChanged, ct).ConfigureAwait(false);
            var seen = changed.FactIds.Count == 0
                ? []
                : await memory.VisibleFactsAsync(changed.FactIds, scope.Scope, ct).ConfigureAwait(false);
            if (visible.Count + seen.Count(id => !visible.Contains(id)) > MaxChanged && visible.Count > 0)
                // more of the scope's facts changed than one answer carries: complete up to the last read that fit
                break;
            visible.UnionWith(seen);
            covered = changed.UntilSeq;
            if (!changed.Truncated)
                break;
        }

        // stopped short of untilSeq: truncated, so the client refetches
        var truncated = covered < untilSeq;
        if (visible.Count == 0)
            return new ChangedFacts([], covered, truncated);
        var ids = visible.ToList();
        var matching =
            (await FactRowLoader.RowsAsync(memory, scope.Scope, ids, ct, filter.ToFilter(scope)).ConfigureAwait(false))
            .ToDictionary(r => r.Fact.Id);
        var rest = ids.Where(id => !matching.ContainsKey(id)).ToList();
        var others = rest.Count == 0
            ? new Dictionary<long, FactRow>()
            : (await FactRowLoader.RowsAsync(memory, scope.Scope, rest, ct).ConfigureAwait(false)).ToDictionary(r =>
                r.Fact.Id);
        return new ChangedFacts(ChangedOf(ids, matching, others, scope), covered, truncated);
    }

    /// <summary>The changed facts in id order: a filter match first, else a fact the scope sees that no longer matches.</summary>
    private static List<ChangedFact> ChangedOf(List<long> ids, Dictionary<long, FactRow> matching,
        Dictionary<long, FactRow> others, FactScope scope)
    {
        var facts = new List<ChangedFact>(ids.Count);
        foreach (var id in ids)
            if (matching.TryGetValue(id, out var m))
                facts.Add(new ChangedFact(new FactNode(m, scope), true, m.Group, FactOrderKey.Of(m.Key)));
            else if (others.TryGetValue(id, out var o))
                facts.Add(new ChangedFact(new FactNode(o, scope), false, o.Group, FactOrderKey.Of(o.Key)));
        return facts;
    }

    /// <summary>
    ///     The import review of the roots the scope owns whole (architecture 8.1, V2(a): a work project's never holds a personal root): the
    ///     line totals of the import's verify and what it could not
    ///     resolve, the similar pairs the owner has not kept apart (Search off: none, <c>vectorsUsed</c> false), and the
    ///     scope's directories
    ///     and how many of them are switched. An unresolved item whose file is a card the scope does not see is left out and
    ///     not counted (V3).
    /// </summary>
    public async Task<ImportReview> GetImportReviewAsync(FactScopeInput scope, FactRowLoader rows,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var memory = MemoryReads.Memory(context);
        var importer = MemoryReads.Service<IMemoryImporter>(context.Services);
        var directories = MemoryReads.Service<IMemoryDirectories>(context.Services);
        var config = context.Services.GetRequiredService<MemoryConfig>();
        var resolved = await FactScope.OfAsync(scope, context, ct).ConfigureAwait(false);
        // architecture 8.1, V2(a): a work project never verifies or counts a personal root
        var site = await SiteScopes.OfAsync(resolved, context, ct).ConfigureAwait(false);
        var roots = site.Roots.ToList();
        var report = roots.Count == 0
            ? null
            : await importer.VerifyAsync(new MemoryImportOptions(roots, false) { Configured = config.Roots }, ct)
                .ConfigureAwait(false);
        // VerifyAsync fills only the coverage failures and unreadable files: link and cut lists are filled by an import alone, so
        // they are left out here.
        // V3: an item whose file is an unseen card, or in no root of the scope's, is left out and not counted
        var unresolved = report is null
            ? []
            : report.CoverageFailures.Select(c => new UnresolvedItem("coverage", c.RealPath,
                    c.LostLines.Count > 0 ? c.LostLines[0] : null,
                    $"{c.LostLines.Count} lines the cut did not cover"))
                .Concat(report.Unreadable.Select(u => new UnresolvedItem("unreadable", u.Path, null, u.Reason)))
                .Where(u => site.PathOf(u.Card) is not null).ToList();

        var dirs = (await directories.ListAsync(ct).ConfigureAwait(false))
            .Where(d => site.OwnsDirectory(d.OrgId, d.ProjectId)).ToList();

        var similar = context.Services.GetService<SimilarFacts>();
        var pairs = similar is null
            ? new SimilarReport([], false)
            : await similar.PairsAsync(resolved.Scope, ct).ConfigureAwait(false);
        var candidates = pairs.Pairs.Select(p => (p.FactA, p.FactB, p.Score)).ToList();
        var kept = new HashSet<(long, long)>();
        foreach (var chunk in candidates.Chunk(500))
            foreach (var (a, b) in await memory.DismissedPairsAsync([.. chunk.Select(c => (c.FactA, c.FactB))], ct)
                         .ConfigureAwait(false))
                kept.Add((Math.Min(a, b), Math.Max(a, b)));
        var offered = candidates.Where(c => !kept.Contains((Math.Min(c.FactA, c.FactB), Math.Max(c.FactA, c.FactB))))
            .ToList();
        var shown = offered.Take(MaxSimilar).ToList();
        var loaded = await rows
            .LoadAsync(
            [
                .. shown.SelectMany(p => new[]
                    { new ScopedFact(resolved.Key, p.FactA), new ScopedFact(resolved.Key, p.FactB) })
            ], ct)
            .ConfigureAwait(false);
        var items = new List<SimilarPairItem>(shown.Count);
        for (var i = 0; i < shown.Count; i++)
            if (loaded[2 * i] is { } a && loaded[2 * i + 1] is { } b)
                items.Add(new SimilarPairItem(new FactNode(a, resolved), new FactNode(b, resolved), shown[i].Score,
                    new StepUpTarget(OwnerActions.MergeFacts,
                        MemoryActions.MergeSubject(new FactRef(a.Fact.Id), new FactRef(b.Fact.Id)))));
        return new ImportReview(report?.SourceLines ?? 0, report?.LinesLanded ?? 0, [.. unresolved.Take(MaxUnresolved)],
            unresolved.Count, items,
            offered.Count, pairs.VectorsUsed, dirs.Count(d => d.State == DirectoryState.Flipped), dirs.Count);
    }

    /// <summary>A filter's card must be visible to the scope: card ids are row ids and can be guessed.</summary>
    /// <exception cref="NotFoundException">The scope does not see the card, or there is none.</exception>
    private static async Task CardInScopeAsync(FactFilterInput filter, FactScope scope, IResolverContext context,
        CancellationToken ct)
    {
        if (filter.Card is { } card && !(await SiteScopes.OfAsync(scope, context, ct).ConfigureAwait(false)).Sees(card))
            throw new NotFoundException($"memory card {card} does not exist or this scope does not see it");
    }

    private static CardBasic Basic(CardListItem c)
    {
        return new CardBasic(c.Id, c.Slug, c.RealPath, c.Type, c.Description, c.OrgId, Owner(c.Owner), []);
    }

    private static SiteCardOwner Owner(CardOwnerKind k)
    {
        return k switch
        {
            CardOwnerKind.File => SiteCardOwner.File,
            CardOwnerKind.Hub => SiteCardOwner.Hub,
            _ => SiteCardOwner.None
        };
    }
}
