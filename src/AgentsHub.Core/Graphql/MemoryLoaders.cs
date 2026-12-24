using System.Collections.Concurrent;
using AgentsHub.Memory;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using GreenDonut;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A fact asked for in a scope (<see cref="FactScope.Key" />): a loader key, so no fact is read outside the scope
///     it is shown in.
/// </summary>
public readonly record struct ScopedFact(string Scope, long Id);

/// <summary>
///     A card as the fact rows and the conflicts name it: its fields, its owner by the one rule of D92 (no directory shows
///     it: none;
///     every one that shows it flipped: the hub; else the file) and the directories that show it.
/// </summary>
public sealed record CardBasic(
    long Id,
    string Slug,
    string RealPath,
    FactType? Type,
    string? Description,
    long OrgId,
    SiteCardOwner Owner,
    IReadOnlyList<CardShown> Shown);

public sealed record CardShown(long DirectoryId, long OrgId, long? ProjectId);

/// <summary>
///     The memory reads a request shares: the cards of the tree per scope (<see cref="IMemoryCards.CardsAsync" />, read at
///     most once a
///     request, only by a field that needs a card's counts).
/// </summary>
public sealed class MemoryRequest
{
    private const string ContextKey = "agentshub.memoryRequest";

    private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyDictionary<long, CardListItem>>>> _cards =
        new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, Lazy<Task<SiteScopes>>> _scopes = new(StringComparer.Ordinal);
    private readonly IServiceProvider _services;

    private MemoryRequest(IServiceProvider services)
    {
        _services = services;
    }

    public static MemoryRequest Of(IResolverContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = context.ContextData;
        lock (data)
        {
            if (data.TryGetValue(ContextKey, out var found) && found is MemoryRequest request)
                return request;
            var created = new MemoryRequest(context.Services);
            data[ContextKey] = created;
            return created;
        }
    }

    /// <summary>The cards the scope sees, by id (at most <see cref="MemoryCards.MaxCards" />).</summary>
    public async Task<IReadOnlyDictionary<long, CardListItem>> CardsAsync(FactScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var cards = MemoryReads.Service<IMemoryCards>(_services);
        return await _cards.GetOrAdd(scope.Key, _ => new Lazy<Task<IReadOnlyDictionary<long, CardListItem>>>(async () =>
                (await cards.CardsAsync(scope.Scope, CancellationToken.None).ConfigureAwait(false)).Cards
                .ToDictionary(c => c.Id)))
            .Value.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>What the scope sees (architecture 8.1), read once a request.</summary>
    /// <param name="services">The asking resolver's services: the request's first ones may be gone by now.</param>
    /// <param name="known">The request's organisations and projects (<see cref="TaskScopes" />).</param>
    public async Task<SiteScopes> ScopesAsync(FactScope scope, IServiceProvider services, TaskScopes known,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return await _scopes.GetOrAdd(scope.Key,
                _ => new Lazy<Task<SiteScopes>>(() =>
                    SiteScopes.LoadAsync(scope, services, known, CancellationToken.None)))
            .Value.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    ///     After a committed memory write, drops everything the request read before it, so its own answer and the next
    ///     mutation read what stands now.
    /// </summary>
    public static void Written(IResolverContext context)
    {
        var request = Of(context);
        request._cards.Clear();
        request._scopes.Clear();
        TaskScopes.Drop(context);
        context.DataLoader<FactRowLoader>().ClearCache();
        context.DataLoader<FactCardsLoader>().ClearCache();
        context.DataLoader<CardByIdLoader>().ClearCache();
        context.DataLoader<FactConflictLoader>().ClearCache();
        context.DataLoader<SupersededByLoader>().ClearCache();
    }

    /// <summary>Seeds the scope's cards from a listing this request read already.</summary>
    public void Seed(FactScope scope, IReadOnlyList<CardListItem> cards)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(cards);
        IReadOnlyDictionary<long, CardListItem> byId = cards.ToDictionary(c => c.Id);
        _cards.TryAdd(scope.Key, new Lazy<Task<IReadOnlyDictionary<long, CardListItem>>>(Task.FromResult(byId)));
    }
}

/// <summary>
///     Fact rows by scope and id, one <see cref="IMemoryService.QueryFactsAsync" /> per scope and 100 ids in a batch: the
///     row of a fact
///     the scope sees (retired ones included), none for a fact it does not see.
/// </summary>
public sealed class FactRowLoader(IServiceProvider services, IBatchScheduler scheduler, DataLoaderOptions options)
    : BatchDataLoader<ScopedFact, FactRow>(scheduler, options)
{
    public const int Batch = 100;

    protected override async Task<IReadOnlyDictionary<ScopedFact, FactRow>> LoadBatchAsync(
        IReadOnlyList<ScopedFact> keys, CancellationToken cancellationToken)
    {
        var memory = MemoryReads.Service<IMemoryService>(services);
        var result = new Dictionary<ScopedFact, FactRow>();
        foreach (var group in keys.GroupBy(k => k.Scope, StringComparer.Ordinal))
            foreach (var row in await RowsAsync(memory, FactScope.FromKey(group.Key).Scope,
                             [.. group.Select(k => k.Id).Distinct()], cancellationToken)
                         .ConfigureAwait(false))
                result[new ScopedFact(group.Key, row.Fact.Id)] = row;
        return result;
    }

    /// <summary>The rows of <paramref name="ids" /> the scope sees, in batches of 100.</summary>
    public static async Task<IReadOnlyList<FactRow>> RowsAsync(IMemoryService memory, OrgScope scope,
        IReadOnlyList<long> ids, CancellationToken ct,
        FactFilter? filter = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(ids);
        var rows = new List<FactRow>();
        var all = filter ?? new FactFilter(scope, IncludePersonal: true, IncludeRetired: true);
        foreach (var chunk in ids.Chunk(Batch))
            rows.AddRange((await memory.QueryFactsAsync(all with { Ids = chunk }, FactOrder.StaleFirst, null, Batch, ct)
                .ConfigureAwait(false)).Rows);
        return rows;
    }
}

/// <summary>
///     The cards that show each fact now, by slug, in one read. Keyed by the fact alone, so it holds cards of any scope:
///     the node
///     keeps those the scope sees (<see cref="CardByIdLoader" />, architecture 8.1, V2) before anything of them is sent.
/// </summary>
public sealed class FactCardsLoader(HubReader reader, IBatchScheduler scheduler, DataLoaderOptions options)
    : BatchDataLoader<long, IReadOnlyList<CardBasic>>(scheduler, options)
{
    protected override async Task<IReadOnlyDictionary<long, IReadOnlyList<CardBasic>>> LoadBatchAsync(
        IReadOnlyList<long> keys,
        CancellationToken cancellationToken)
    {
        return await reader.ReadAsync<MemoryDbContext, IReadOnlyDictionary<long, IReadOnlyList<CardBasic>>>(
            async (db, c) =>
            {
                var ids = keys.Distinct().ToList();
                var shows = await db.CardFacts.Where(cf => ids.Contains(cf.FactId) && !cf.IsRemoved)
                    .Select(cf => new { cf.FactId, cf.CardId })
                    .Distinct().ToListAsync(c).ConfigureAwait(false);
                var cards = await CardReads.BasicAsync(db, [.. shows.Select(s => s.CardId).Distinct()], c)
                    .ConfigureAwait(false);
                var byFact = shows.ToLookup(s => s.FactId, s => s.CardId);
                return ids.ToDictionary(id => id, id => (IReadOnlyList<CardBasic>)
                [
                    .. byFact[id].Select(card => cards[card])
                        .OrderBy(k => k.Slug, StringComparer.Ordinal).ThenBy(k => k.RealPath, StringComparer.Ordinal)
                ]);
            }, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>A card asked for in a scope (<see cref="FactScope.Key" />).</summary>
public readonly record struct ScopedCard(string Scope, long Id);

/// <summary>Cards by scope and id, in one read and one visibility check per scope: none for a card the scope does not see.</summary>
public sealed class CardByIdLoader(
    HubReader reader,
    IServiceProvider services,
    IBatchScheduler scheduler,
    DataLoaderOptions options)
    : BatchDataLoader<ScopedCard, CardBasic>(scheduler, options)
{
    protected override async Task<IReadOnlyDictionary<ScopedCard, CardBasic>> LoadBatchAsync(
        IReadOnlyList<ScopedCard> keys, CancellationToken cancellationToken)
    {
        var ids = keys.Select(k => k.Id).Distinct().ToList();
        var cards = await reader.ReadAsync<MemoryDbContext, Dictionary<long, CardBasic>>(
                async (db, c) => await CardReads.BasicAsync(db, ids, c).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);
        var result = new Dictionary<ScopedCard, CardBasic>();
        foreach (var group in keys.GroupBy(k => k.Scope, StringComparer.Ordinal))
        {
            var seen = await CardReads.SeenAsync(services, FactScope.FromKey(group.Key).Scope,
                    [.. group.Select(k => k.Id).Distinct()], cancellationToken)
                .ConfigureAwait(false);
            foreach (var k in group)
                if (seen.Contains(k.Id) && cards.TryGetValue(k.Id, out var card))
                    result[k] = card;
        }

        return result;
    }
}

/// <summary>
///     An open conflict that names a fact. <paramref name="CardShowsFact" />: the fact is live and the conflict's
///     <paramref name="Card" /> shows it (the node still checks the card against the scope, architecture 8.1, V2);
///     <paramref name="Sides" />: the other facts' rows, null when not asked.
/// </summary>
public sealed record FactConflictOf(
    FileConflict Conflict,
    bool CardShowsFact,
    CardBasic Card,
    ConflictSides? Sides = null);

/// <summary>
///     The open conflicts naming each fact, newest first; side rows are read here when asked, so no resolver loads them in
///     a later step. Asked only for visible facts; unseen sides have no row.
/// </summary>
public sealed class FactConflictLoader(
    HubReader reader,
    IServiceProvider services,
    IBatchScheduler scheduler,
    DataLoaderOptions options)
    : BatchDataLoader<ConflictKey, IReadOnlyList<FactConflictOf>>(scheduler, options)
{
    protected override async Task<IReadOnlyDictionary<ConflictKey, IReadOnlyList<FactConflictOf>>> LoadBatchAsync(
        IReadOnlyList<ConflictKey> keys,
        CancellationToken cancellationToken)
    {
        var open = await OpenAsync([.. keys.Select(k => k.Id).Distinct()], cancellationToken).ConfigureAwait(false);
        var memory = MemoryReads.Service<IMemoryService>(services);
        var result = new Dictionary<ConflictKey, IReadOnlyList<FactConflictOf>>();
        foreach (var group in keys.Where(k => open.ContainsKey(k.Id)).GroupBy(k => k.Scope, StringComparer.Ordinal))
        {
            // the asked fact's own side is the node's row already
            var others = group.Where(k => k.Sides)
                .SelectMany(k => open[k.Id].SelectMany(c => new[] { c.Conflict.HubFactId, c.Conflict.FileFactId })
                    .OfType<long>().Where(id => id != k.Id))
                .Distinct().ToList();
            var rows = (await FactRowLoader.RowsAsync(memory, FactScope.FromKey(group.Key).Scope, others,
                cancellationToken).ConfigureAwait(false)).ToDictionary(r => r.Fact.Id);
            FactRow? Row(long? id) => id is { } fact && rows.TryGetValue(fact, out var row) ? row : null;
            foreach (var k in group)
                result[k] = k.Sides
                    ?
                    [
                        .. open[k.Id].Select(c => c with
                        {
                            Sides = new ConflictSides(Row(c.Conflict.HubFactId), Row(c.Conflict.FileFactId))
                        })
                    ]
                    : open[k.Id];
        }

        return result;
    }

    /// <summary>The open conflicts that name each of <paramref name="keys" />, newest first, their sides not read yet.</summary>
    private async Task<IReadOnlyDictionary<long, IReadOnlyList<FactConflictOf>>> OpenAsync(IReadOnlyList<long> keys,
        CancellationToken cancellationToken)
    {
        return await reader.ReadAsync<MemoryDbContext, IReadOnlyDictionary<long, IReadOnlyList<FactConflictOf>>>(
            async (db, c) =>
            {
                var ids = keys.Distinct().ToList();
                var open = await db.Conflicts.Where(k => k.ResolvedAt == null
                                                         && ((k.HubFactId != null && ids.Contains(k.HubFactId.Value)) ||
                                                             (k.FileFactId != null &&
                                                              ids.Contains(k.FileFactId.Value))))
                    .ToListAsync(c).ConfigureAwait(false);
                var cardIds = open.Select(k => k.CardId).Distinct().ToList();
                var shows = (await (from cf in db.CardFacts
                                    where !cf.IsRemoved && ids.Contains(cf.FactId) && cardIds.Contains(cf.CardId)
                                    join f in db.Facts on cf.FactId equals f.Id
                                    where f.ValidTo == null
                                    select new { cf.CardId, cf.FactId }).ToListAsync(c).ConfigureAwait(false))
                    .Select(x => (x.CardId, x.FactId)).ToHashSet();
                var cards = await CardReads.BasicAsync(db, cardIds, c).ConfigureAwait(false);
                var result = new Dictionary<long, List<FactConflictOf>>();
                foreach (var k in open.OrderByDescending(k => k.DetectedAt).ThenByDescending(k => k.Id))
                    foreach (var id in new[] { k.HubFactId, k.FileFactId }.OfType<long>().Distinct())
                        if (ids.Contains(id))
                        {
                            if (!result.TryGetValue(id, out var list))
                                result[id] = list = [];
                            list.Add(new FactConflictOf(k, shows.Contains((k.CardId, id)), cards[k.CardId]));
                        }

                return result.ToDictionary(x => x.Key, x => (IReadOnlyList<FactConflictOf>)x.Value);
            }, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
///     The row of the newest visible fact that superseded each fact; the row comes with it, so no resolver loads it in a
///     later step.
/// </summary>
public sealed class SupersededByLoader(
    HubReader reader,
    IServiceProvider services,
    IBatchScheduler scheduler,
    DataLoaderOptions options)
    : BatchDataLoader<ScopedFact, FactRow>(scheduler, options)
{
    protected override async Task<IReadOnlyDictionary<ScopedFact, FactRow>> LoadBatchAsync(
        IReadOnlyList<ScopedFact> keys,
        CancellationToken cancellationToken)
    {
        var ids = keys.Select(k => k.Id).Distinct().ToList();
        var successors = await reader.ReadAsync<MemoryDbContext, ILookup<long, long>>(async (db, c) =>
                (await db.Facts.Where(f => f.SupersedesId != null && ids.Contains(f.SupersedesId.Value))
                    .Select(f => new { Of = f.SupersedesId!.Value, f.Id }).ToListAsync(c).ConfigureAwait(false))
                .ToLookup(x => x.Of, x => x.Id),
            cancellationToken).ConfigureAwait(false);
        var memory = MemoryReads.Service<IMemoryService>(services);
        var all = successors.SelectMany(g => g).Distinct().ToList();
        var result = new Dictionary<ScopedFact, FactRow>();
        foreach (var group in keys.GroupBy(k => k.Scope, StringComparer.Ordinal))
        {
            var seen = (await FactRowLoader.RowsAsync(memory, FactScope.FromKey(group.Key).Scope, all,
                cancellationToken).ConfigureAwait(false)).ToDictionary(r => r.Fact.Id);
            foreach (var k in group)
            {
                var next = successors[k.Id].Where(seen.ContainsKey).DefaultIfEmpty(0).Max();
                if (next > 0)
                    result[k] = seen[next];
            }
        }

        return result;
    }
}

internal static class CardReads
{
    /// <summary>The ids <see cref="IMemoryService.VisibleFactsAsync" /> takes in one call.</summary>
    public const int VisibleBatch = 200;

    /// <summary>
    ///     Those of <paramref name="cardIds" /> the scope sees, by the site's one card rule (architecture 8.1, V2,
    ///     <see cref="IMemoryService.SiteCardsAsync" />).
    /// </summary>
    public static async Task<HashSet<long>> SeenAsync(IServiceProvider services, OrgScope scope,
        IReadOnlyList<long> cardIds, CancellationToken ct)
    {
        if (cardIds.Count == 0)
            return [];
        return
        [
            .. await MemoryReads.Service<IMemoryService>(services).SiteCardsAsync(cardIds, scope, ct)
                .ConfigureAwait(false)
        ];
    }

    /// <summary>The cards by id with their owner (D92's rule, as <c>CardOwnership</c>) and the directories that show them.</summary>
    public static async Task<Dictionary<long, CardBasic>> BasicAsync(MemoryDbContext db, IReadOnlyList<long> ids,
        CancellationToken ct)
    {
        if (ids.Count == 0)
            return [];
        var cards = await db.Cards.Where(k => ids.Contains(k.Id))
            .Select(k => new { k.Id, k.Slug, k.RealPath, k.Type, k.Description, k.OrgId })
            .ToListAsync(ct).ConfigureAwait(false);
        var shown = (await (from v in db.CardVisibilities
                            where ids.Contains(v.CardId) && !v.IsRemoved
                            join d in db.Directories on v.DirectoryId equals d.Id
                            select new { v.CardId, DirectoryId = d.Id, d.OrgId, d.ProjectId, d.State }).ToListAsync(ct)
                .ConfigureAwait(false))
            .ToLookup(x => x.CardId);
        return cards.ToDictionary(k => k.Id, k =>
        {
            var by = shown[k.Id].OrderBy(x => x.DirectoryId).ToList();
            var owner = by.Count == 0 ? SiteCardOwner.None :
                by.All(x => x.State == DirectoryState.Flipped) ? SiteCardOwner.Hub : SiteCardOwner.File;
            return new CardBasic(k.Id, k.Slug, k.RealPath, k.Type, k.Description, k.OrgId, owner,
                [.. by.Select(x => new CardShown(x.DirectoryId, x.OrgId, x.ProjectId))]);
        });
    }
}

/// <summary>
///     The services the memory fields read through: absent on a hub with Memory off, where every memory field but
///     <c>memoryEnabled</c> is refused (D148).
/// </summary>
public static class MemoryReads
{
    public const string Off = "memory is not enabled on this hub";

    /// <exception cref="RefusedException">Memory is off.</exception>
    public static T Service<T>(IServiceProvider services) where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetService<T>() ?? throw new RefusedException(Off);
    }

    /// <exception cref="RefusedException">Memory is off.</exception>
    public static IMemoryService Memory(IResolverContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Service<IMemoryService>(context.Services);
    }
}