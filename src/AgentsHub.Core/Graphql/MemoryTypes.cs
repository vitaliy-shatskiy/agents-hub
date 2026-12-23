using System.Collections.Frozen;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Memory;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types.Relay;
using Path = System.IO.Path;

namespace AgentsHub.Core.Graphql;

/// <summary>A fact's state on the site: fresh, stale ("check", the agents' word), retired.</summary>
[GraphQLName("Freshness")]
public enum SiteFreshness
{
    Fresh,
    Check,
    Retired
}

/// <summary>Who holds the truth of a card file (D92): no directory shows it, its file, or the hub.</summary>
[GraphQLName("CardOwner")]
public enum SiteCardOwner
{
    None,
    File,
    Hub
}

public sealed record FactSource(string Kind, string? Ref);

/// <summary>
///     A fact, a Relay node over <c>F-&lt;id&gt;</c>. Every link is read in the node's scope (architecture 8.1: null or left out
///     outside it). A write answers in the caller's scope; a fact it moved out, and every answer of a write that names no
///     scope, is bare: <c>movedOut</c> true, only the fact's own fields, lists empty and objects null - refetch it in your
///     scope. <c>node(id)</c> carries no scope, so it answers null.
/// </summary>
[Node]
[GraphQLName("Fact")]
public sealed class FactNode(FactRow row, FactScope scope, bool movedOut = false)
{
    public const int MaxHistory = 20, MaxChain = 20, MaxCards = 50;

    private const string CardSourceKind = "card";

    private FactView View => row.Fact;

    internal FactRow Row => row;

    /// <summary>
    ///     True when this answer is not read in the caller's scope: the write moved the fact out of it, or the write names no
    ///     scope.
    ///     Only the fact's own fields are filled (its words, organisation, freshness, check and revision); <c>project</c>,
    ///     <c>source.ref</c>,
    ///     <c>fileOwnedPath</c> and every link are null, every list is empty, <c>owner</c> is NONE. Refetch the fact in your
    ///     scope.
    /// </summary>
    public bool MovedOut => movedOut;

    /// <summary>The display id; the node id is built from it.</summary>
    public string Id => View.DisplayId;

    /// <summary>The internal id: a <c>fact</c> change event's <c>entityId</c>.</summary>
    public long RowId => View.Id;

    public string DisplayId => View.DisplayId;
    public FactType Type => View.Type;
    public string? Kind => View.Kind;
    public string Text => View.Text;
    public string? Why => View.Why;
    public string? HowToApply => View.HowToApply;

    public DateTimeOffset ValidFrom => View.ValidFrom;
    public DateTimeOffset? ValidTo => View.ValidTo;

    public DateTimeOffset? VerifiedAt => View.VerifiedAt;
    public SiteFreshness Freshness => MemoryShapes.Freshness(View);

    /// <summary>A registered check failed, is overdue or never ran (D143).</summary>
    public bool NeedsCheck => row.NeedsCheck;

    public string? CheckId => View.CheckId;

    public string? RetireReason => View.RetireReason;

    public long Revision => View.Revision;

    /// <summary>When any field last changed (a stale mark too), with the server's full precision.</summary>
    public DateTimeOffset UpdatedAt => row.Key.UpdatedAt;

    /// <summary>The same fact, bare (architecture 8.1, V4).</summary>
    internal FactNode Bare()
    {
        return new FactNode(row, scope, true);
    }

    public async Task<string> GetOrgNameAsync(IResolverContext context, CancellationToken ct)
    {
        return (await TaskScopes.Of(context).OrgsAsync(ct).ConfigureAwait(false))
            .FirstOrDefault(o => o.Id == View.OrgId)?.Name ?? "";
    }

    /// <summary>The fact's organisation is a work one.</summary>
    public Task<bool> GetWorkAsync(IResolverContext context, CancellationToken ct)
    {
        return TaskScopes.Of(context).IsWorkAsync(View.OrgId, ct);
    }

    public async Task<ProjectNode?> GetProjectAsync(IResolverContext context, CancellationToken ct)
    {
        return !movedOut && View.ProjectId is { } id &&
               (await TaskScopes.Of(context).ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p => p.Id == id) is
               { } p
            ? new ProjectNode(p)
            : null;
    }

    /// <summary>
    ///     Where the fact came from: <c>ref</c> is the card's path for a card's fact, null when the scope does not see that
    ///     card (architecture 8.1
    ///     V3: the fact may stand in a card of another project, and the first card that held it names it).
    /// </summary>
    public async Task<FactSource> GetSourceAsync(IResolverContext context, CancellationToken ct)
    {
        if (movedOut)
            return new FactSource(View.SourceKind, null);
        if (!string.Equals(View.SourceKind, CardSourceKind, StringComparison.Ordinal))
            return new FactSource(View.SourceKind, View.SourceRef);
        return new FactSource(View.SourceKind,
            (await SiteScopes.OfAsync(scope, context, ct).ConfigureAwait(false)).PathOf(View.SourceRef));
    }

    /// <summary>
    ///     One line per source that marked the fact stale; empty while it is fresh. A card or file the scope does not see is
    ///     named
    ///     "(outside this scope)" (architecture 8.1, V3).
    /// </summary>
    public async Task<IReadOnlyList<string>> GetStaleReasonsAsync(IResolverContext context, CancellationToken ct)
    {
        return movedOut
            ? []
            : (await SiteScopes.OfAsync(scope, context, ct).ConfigureAwait(false)).Reasons(MemoryShapes.Reasons(View));
    }

    /// <summary>
    ///     The file, when a card of the fact is in a shadow-phase directory; the hub, when it is shown only by flipped ones;
    ///     none
    ///     when no directory shows it.
    /// </summary>
    public async Task<SiteCardOwner> GetOwnerAsync(FactCardsLoader loader, CardByIdLoader cardsById,
        CancellationToken ct)
    {
        // the row's flag counts only cards the scope sees (architecture 8.1, V5)
        if (movedOut)
            return SiteCardOwner.None;
        if (row.FileOwned && View.ValidTo is null)
            return SiteCardOwner.File;
        var cards = await CardsOfAsync(loader, cardsById, ct).ConfigureAwait(false);
        return cards.Any(c => c.Owner == SiteCardOwner.File) ? SiteCardOwner.File
            : cards.Any(c => c.Owner == SiteCardOwner.Hub) ? SiteCardOwner.Hub : SiteCardOwner.None;
    }

    /// <summary>The path of the first file-owned card that shows the fact and the scope sees; null when none (architecture 8.1, V3).</summary>
    public async Task<string?> GetFileOwnedPathAsync(FactCardsLoader loader, CardByIdLoader cardsById,
        CancellationToken ct)
    {
        return movedOut ? null
            : View.ValidTo is null ? row.FileOwnedPath
            : (await CardsOfAsync(loader, cardsById, ct).ConfigureAwait(false))
            .Where(c => c.Owner == SiteCardOwner.File).Select(c => c.RealPath)
            .Order(StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>The cards that show the fact, by slug; at most <paramref name="first" /> (1 to 50).</summary>
    public async Task<IReadOnlyList<MemoryCardNode>> GetCardsAsync(FactCardsLoader loader, CardByIdLoader cardsById,
        CancellationToken ct,
        int? first = MaxCards)
    {
        return
        [
            .. (await CardsOfAsync(loader, cardsById, ct).ConfigureAwait(false))
            .Take(Math.Clamp(first ?? MaxCards, 1, MaxCards))
            .Select(c => new MemoryCardNode(c, scope))
        ];
    }

    public async Task<int> GetCardCountAsync(FactCardsLoader loader, CardByIdLoader cardsById, CancellationToken ct)
    {
        return (await CardsOfAsync(loader, cardsById, ct).ConfigureAwait(false)).Count;
    }

    /// <summary>
    ///     The cards that show the fact and the scope sees (architecture 8.1, V2: one fact can stand in the cards of two projects): those
    ///     the row,
    ///     read in the scope, names (<see cref="FactRow.SiteCardIds" />), so no further read.
    /// </summary>
    private async Task<IReadOnlyList<CardBasic>> CardsOfAsync(FactCardsLoader loader, CardByIdLoader cardsById,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(cardsById);
        if (movedOut || row.SiteCardIds.Count == 0)
            return [];
        var all = await loader.LoadAsync(View.Id, ct).ConfigureAwait(false) ?? [];
        return [.. all.Where(c => row.SiteCardIds.Contains(c.Id))];
    }

    public Task<FactNode?> GetSupersedesAsync(FactRowLoader rows, CancellationToken ct)
    {
        return MemoryShapes.FactAsync(rows, scope, movedOut ? null : View.SupersedesId, ct);
    }

    public async Task<FactNode?> GetSupersededByAsync(SupersededByLoader successors, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(successors);
        if (movedOut)
            return null;
        return await successors.LoadAsync(new ScopedFact(scope.Key, View.Id), ct).ConfigureAwait(false) is { } next
            ? new FactNode(next, scope)
            : null;
    }

    public Task<FactNode?> GetMergedIntoAsync(FactRowLoader rows, CancellationToken ct)
    {
        return MemoryShapes.FactAsync(rows, scope, movedOut ? null : View.MergedIntoId, ct);
    }

    /// <summary>
    ///     The newest open back-flow conflict that names the fact on a card the scope sees (its <c>card</c> is non-null); null
    ///     when
    ///     none.
    /// </summary>
    public async Task<FactConflictNode?> GetConflictAsync(FactConflictLoader loader, CardByIdLoader cards,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(context);
        if (movedOut || !row.HasConflict)
            return null;
        // the sides' rows come with the conflicts only when the query asks a side: a list asking the conflict's id reads none
        var key = new ConflictKey(scope.Key, View.Id, context.IsSelected(FactConflictNode.SideFields));
        var open = await loader.LoadAsync(key, ct).ConfigureAwait(false) ?? [];
        if (open.Count == 0)
            return null;
        // the row's card is already seen; newer conflicts on other cards are checked in the scope, and the node keeps the card read
        var shown = open.ToList().FindIndex(k => row.SiteCardIds.Contains(k.Conflict.CardId));
        var check = shown < 0 ? open : open.Take(shown).ToList();
        if (check.Count > 0)
        {
            var seen = await cards.LoadAsync([.. check.Select(k => new ScopedCard(scope.Key, k.Conflict.CardId))], ct)
                .ConfigureAwait(false);
            for (var i = 0; i < check.Count; i++)
                if (seen[i] is { } card)
                    return new FactConflictNode(check[i].Conflict, scope, card, SidesOf(check[i]));
        }

        return shown < 0
            ? null
            : new FactConflictNode(open[shown].Conflict, scope, open[shown].Card, SidesOf(open[shown]));
    }

    /// <summary>
    ///     The conflict's sides with this fact's own side filled from its row (the loader reads only the others); null when
    ///     the query asks no side.
    /// </summary>
    private ConflictSides? SidesOf(FactConflictOf of)
    {
        if (of.Sides is not { } read)
            return null;
        var hub = of.Conflict.HubFactId == View.Id ? row : read.Hub;
        var file = of.Conflict.FileFactId == View.Id ? row : read.File;
        return new ConflictSides(hub, file);
    }

    /// <summary>
    ///     The fact's own change-log rows, newest first, 20 per page. A fact may move between organisations, so every row is
    ///     kept and unseen cards and files are redacted (V3).
    /// </summary>
    public async Task<FactHistoryConnection> GetHistoryAsync(IResolverContext context, CancellationToken ct,
        int? first = MaxHistory, string? after = null)
    {
        if (movedOut)
            return new FactHistoryConnection([], PageInfo.Forward(Array.Empty<FactHistoryEdge>(), e => e.Cursor, false),
                0);
        var memory = MemoryReads.Memory(context);
        var site = await SiteScopes.OfAsync(scope, context, ct).ConfigureAwait(false);
        long? before = after is null ? null : MemoryCursor.HistorySeq(after);
        var page = await memory
            .FactHistoryAsync(new FactRef(View.Id), TaskCursor.Take(first, MaxHistory, MaxHistory), before, ct)
            .ConfigureAwait(false);
        var edges = page.Items.Select(i => new FactHistoryEdge(MemoryCursor.OfHistory(i.Seq), new FactHistoryEntry(
            i.Seq, i.Op,
            new Provenance(i.By.At, i.By.Agent, i.By.Session, null, null, null),
            [.. i.Changes.Select(c => Diff(site, c))]))).ToList();
        return new FactHistoryConnection(edges, PageInfo.Forward(edges, e => e.Cursor, page.HasMore), page.Total);
    }

    private static FieldDiff Diff(SiteScopes site, FactFieldDiff c)
    {
        return c.Field switch
        {
            "staleReason" => new FieldDiff(c.Field, site.ReasonText(c.From), site.ReasonText(c.To)),
            "sourceRef" => new FieldDiff(c.Field, SourceRef(site, c.From), SourceRef(site, c.To)),
            // an id is no name: the organisation's name and the project's key, when the scope shows them (V3)
            "orgId" => new FieldDiff(c.Field, site.OrgLabel(c.From), site.OrgLabel(c.To)),
            "projectId" => new FieldDiff(c.Field, site.ProjectLabel(c.From), site.ProjectLabel(c.To)),
            _ => new FieldDiff(c.Field, c.From, c.To)
        };
    }

    /// <summary>A source ref that is a path is kept only when the scope sees it; a session id (no path) stays.</summary>
    private static string? SourceRef(SiteScopes site, string? value)
    {
        return value is not null && Path.IsPathFullyQualified(value) ? site.PathOf(value) : value;
    }

    /// <summary>
    ///     D145: for a stale fact, the changes of its cited files (at most 5) since it was verified or created, read by the
    ///     hub's git in the configured repositories only; empty for a fresh or retired fact.
    /// </summary>
    public async Task<IReadOnlyList<SourceChange>> GetSourceChangesAsync(IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (movedOut || !View.IsStale || View.ValidTo is not null)
            return [];
        var graph = context.Services.GetService<IGraphService>();
        var history = context.Services.GetService<ISourceHistory>();
        if (graph is null || history is null)
            return [];
        var terms = FactTerms.From(View.Text, View.Why, View.HowToApply);
        var since = View.VerifiedAt ?? View.ValidFrom;

        // the field is non-null inside every fact list: a read that throws answers a problem sentence, never an error that nulls the list
        SourceChange Failed(Exception ex, string path, string problem)
        {
            if (context.Services.GetService<ILoggerFactory>() is { } logs)
                MemoryLog.SourceChangesFailed(logs.CreateLogger<FactNode>(), View.DisplayId, path, problem, ex);
            return new SourceChange(path, null, since, [], 0, [], [], 0, 0, false, terms, problem);
        }

        // edges parsed from unseen cards are left out (architecture 8.1, V6)
        var site = await SiteScopes.OfAsync(scope, context, ct).ConfigureAwait(false);
        if (site.HiddenSources.Count > 0)
            graph = graph.WithoutSources(site.HiddenSources);
        List<string> cited;
        try
        {
            cited =
            [
                .. (await graph.NeighborsAsync(new NodeRef(NodeKinds.Fact, View.DisplayId), 1, [EdgeKinds.Cites], 200,
                    ct, WalkDirection.Out,
                    [View.OrgId]).ConfigureAwait(false))
                .Where(n => string.Equals(n.Node.Ref.Kind, NodeKinds.File, StringComparison.Ordinal))
                .Select(n => n.Node.Ref.Key)
                .Take(SourceHistoryLimits.MaxFiles)
            ];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [Failed(ex, "", "the hub could not read the files the fact cites")];
        }

        if (cited.Count == 0)
            return [];
        // the repositories of the machine config's roots the scope owns (architecture 8.1), never one a request names
        var repositories = site.Roots.Select(r => r.RepoPath).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var changes = new List<SourceChange>(cited.Count);
        foreach (var file in cited)
            try
            {
                changes.Add(await history.ChangesSinceAsync(Path.GetFullPath(file), since, repositories, terms, ct)
                    .ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                changes.Add(Failed(ex, file, $"the hub could not read what changed in {file}"));
            }

        return changes;
    }

    /// <summary>The fact as of <paramref name="at" /> from its change log; null before it existed.</summary>
    public async Task<FactVersion?> GetAsOfAsync(DateTimeOffset at, IResolverContext context, CancellationToken ct)
    {
        if (movedOut)
            return null;
        var memory = MemoryReads.Memory(context);
        var site = await SiteScopes.OfAsync(scope, context, ct).ConfigureAwait(false);
        var r = new FactRef(View.Id);
        if (await memory.FactAsOfAsync(r, at, ct).ConfigureAwait(false) is not { } v)
            return null;
        // the version's own row: the newest change-log row at or before the moment
        var (seq, since) = (0L, v.ValidFrom);
        for (long? before = null; ;)
        {
            var page = await memory.FactHistoryAsync(r, MaxHistory, before, ct).ConfigureAwait(false);
            if (page.Items.FirstOrDefault(i => i.By.At <= at) is { } item)
            {
                (seq, since) = (item.Seq, item.By.At);
                break;
            }

            if (!page.HasMore || page.Items.Count == 0)
                break;
            before = page.Items[^1].Seq;
        }

        return new FactVersion(seq, since, v.Revision, v.Type, v.Kind, v.Text, v.Why, v.HowToApply, v.ValidFrom,
            v.ValidTo, v.VerifiedAt,
            MemoryShapes.Freshness(v), site.Reasons(MemoryShapes.Reasons(v)), v.RetireReason);
    }

    /// <summary>
    ///     The facts it superseded (oldest first) and its successors up to the live one, each read in this scope, at most
    ///     <paramref name="cap" /> a side; <c>capped</c> when the scope sees more links on a side than the cap (architecture 8.1: never
    ///     for links it
    ///     does not see).
    /// </summary>
    public async Task<SiteFactChain> GetChainAsync(IResolverContext context, FactRowLoader rows, CancellationToken ct,
        int? cap = MaxChain)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (movedOut)
            return new SiteFactChain([], [], false);
        var take = TaskCursor.Take(cap, MaxChain, MaxChain);
        // the whole chain the module gives, then the scope's links of it
        var chain = await MemoryReads.Memory(context).FactChainAsync(new FactRef(View.Id), MaxChain, ct)
            .ConfigureAwait(false);

        async Task<List<FactNode>> InScope(IReadOnlyList<FactView> views)
        {
            return
            [
                .. (await rows.LoadAsync([.. views.Select(v => new ScopedFact(scope.Key, v.Id))], ct)
                    .ConfigureAwait(false))
                .OfType<FactRow>().Select(x => new FactNode(x, scope))
            ];
        }

        var (older, newer) = (await InScope(chain.Older).ConfigureAwait(false),
            await InScope(chain.Newer).ConfigureAwait(false));
        // past the module's own cap the links may be the scope's: a full side of the scope's own then says capped
        var capped = older.Count > take || newer.Count > take ||
                     (chain.Capped && (older.Count == MaxChain || newer.Count == MaxChain));
        // the nearest links: the newest of the older ones (oldest first), the first of the newer ones
        return new SiteFactChain([.. older.Skip(Math.Max(0, older.Count - take))], [.. newer.Take(take)], capped);
    }

    [NodeResolver]
    public static Task<FactNode?> GetAsync(string id)
    {
        _ = id; // no scope: no read
        return Task.FromResult<FactNode?>(null);
    }
}

public sealed record FactVersion(
    long Seq,
    DateTimeOffset At,
    long Revision,
    FactType Type,
    string? Kind,
    string Text,
    string? Why,
    string? HowToApply,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo,
    DateTimeOffset? VerifiedAt,
    SiteFreshness Freshness,
    IReadOnlyList<string> StaleReasons,
    string? RetireReason);

public sealed record FactHistoryEntry(long Seq, string Op, Provenance By, IReadOnlyList<FieldDiff> Changes);

public sealed record FactHistoryEdge(string Cursor, FactHistoryEntry Node);

public sealed record FactHistoryConnection(IReadOnlyList<FactHistoryEdge> Edges, PageInfo PageInfo, int TotalCount);

[GraphQLName("FactChain")]
public sealed record SiteFactChain(IReadOnlyList<FactNode> Older, IReadOnlyList<FactNode> Newer, bool Capped);

/// <summary>A back-flow conflict (D149), a Relay node over its id; <c>node(id)</c> answers null (no scope).</summary>
/// <param name="card">
///     The conflict's card as read when the conflict was found to be one the scope sees (never read again
///     by id).
/// </param>
/// <param name="sides">
///     Its facts' rows as the scope sees them, read with the conflict (<see cref="FactConflictLoader" />); null: read
///     through <see cref="FactRowLoader" /> when asked.
/// </param>
[Node]
[GraphQLName("FactConflict")]
public sealed class FactConflictNode(
    FileConflict conflict,
    FactScope scope,
    CardBasic card,
    ConflictSides? sides = null)
{
    /// <summary>The fields that read a side's fact: asked, the conflict comes with its sides' rows.</summary>
    internal static readonly ISet<string> SideFields =
        new[] { "hubText", "fileText", "hubFact", "fileFact" }.ToFrozenSet(StringComparer.Ordinal);

    public long Id => conflict.Id;
    public long RowId => conflict.Id;

    internal FileConflict Conflict => conflict;

    /// <summary>
    ///     The card, as the scope sees it: <c>memoryConflicts</c> and <c>Fact.conflict</c> give only conflicts on a card the
    ///     scope
    ///     sees.
    /// </summary>
    public MemoryCardNode Card => new(card, scope);

    public string Notice => conflict.Notice;
    public DateTimeOffset DetectedAt => conflict.DetectedAt;

    public long Revision => conflict.Revision;

    /// <summary>The hub's overridden wording; null when it is the wording of a fact the scope does not see.</summary>
    public Task<string?> GetHubTextAsync(FactRowLoader rows, CancellationToken ct)
    {
        return SideAsync(rows, conflict.HubFactId, sides?.Hub, conflict.HubText, ct);
    }

    /// <summary>The file's applied wording; null when it is the wording of a fact the scope does not see.</summary>
    public Task<string?> GetFileTextAsync(FactRowLoader rows, CancellationToken ct)
    {
        return SideAsync(rows, conflict.FileFactId, sides?.File, conflict.FileText, ct);
    }

    private async Task<string?> SideAsync(FactRowLoader rows, long? fact, FactRow? read, string text,
        CancellationToken ct)
    {
        return fact is null || await FactAsync(rows, fact, read, ct).ConfigureAwait(false) is not null
            ? text
            : null;
    }

    public Task<FactNode?> GetHubFactAsync(FactRowLoader rows, CancellationToken ct)
    {
        return FactAsync(rows, conflict.HubFactId, sides?.Hub, ct);
    }

    public Task<FactNode?> GetFileFactAsync(FactRowLoader rows, CancellationToken ct)
    {
        return FactAsync(rows, conflict.FileFactId, sides?.File, ct);
    }

    /// <summary>A side's fact as the scope sees it: from the rows read with the conflict, or through the scoped loader.</summary>
    private Task<FactNode?> FactAsync(FactRowLoader rows, long? fact, FactRow? read, CancellationToken ct)
    {
        if (sides is null || fact is null)
            return MemoryShapes.FactAsync(rows, scope, fact, ct);
        return Task.FromResult(read is null ? null : new FactNode(read, scope));
    }

    [NodeResolver]
    public static Task<FactConflictNode?> GetAsync(long id)
    {
        _ = id; // no scope: no read
        return Task.FromResult<FactConflictNode?>(null);
    }
}

/// <summary>
///     A memory card, a Relay node over its row id; <c>node(id)</c> answers null (no scope). Its counts are of the live
///     facts the
///     scope sees (the tree's card listing, read once a request and only when asked); a card the scope's listing does not
///     hold
///     counts none and does not differ.
/// </summary>
[Node]
[GraphQLName("MemoryCard")]
public sealed class MemoryCardNode(
    CardBasic card,
    FactScope scope,
    CardListItem? listed = null,
    CardStats? stats = null)
{
    public long Id => card.Id;
    public long RowId => card.Id;
    public string Slug => card.Slug;
    public string RealPath => card.RealPath;
    public FactType? Type => card.Type;
    public string? Description => card.Description;

    public SiteCardOwner Owner => card.Owner;

    public async Task<string> GetOrgNameAsync(IResolverContext context, CancellationToken ct)
    {
        return (await TaskScopes.Of(context).OrgsAsync(ct).ConfigureAwait(false))
            .FirstOrDefault(o => o.Id == card.OrgId)?.Name ?? "";
    }

    public Task<bool> GetWorkAsync(IResolverContext context, CancellationToken ct)
    {
        return TaskScopes.Of(context).IsWorkAsync(card.OrgId, ct);
    }

    /// <summary>
    ///     The project of the first directory (by id) of the scope's that shows the card (architecture 8.1, V3); null when that directory
    ///     has no
    ///     project, never another directory's.
    /// </summary>
    public async Task<ProjectNode?> GetProjectAsync(IResolverContext context, CancellationToken ct)
    {
        // no project the scope does not own is named (D108); the doc text stays, it is exported to the schema
        var projects = await TaskScopes.Of(context).ProjectsAsync(ct).ConfigureAwait(false);
        var site = await SiteScopes.OfAsync(scope, context, ct).ConfigureAwait(false);
        var projectId = listed is not null
            ? listed.ProjectId
            : card.Shown.FirstOrDefault(s => site.OwnsCardIn(s, card.Type))?.ProjectId;
        return projectId is { } id && projects.FirstOrDefault(p => p.Id == id) is { } p && site.OwnsProject(p)
            ? new ProjectNode(p)
            : null;
    }

    public async Task<int> GetFactsAsync(IResolverContext context, CancellationToken ct)
    {
        return stats?.Facts ?? (await ListedAsync(context, ct).ConfigureAwait(false))?.Facts ?? 0;
    }

    public async Task<int> GetStaleAsync(IResolverContext context, CancellationToken ct)
    {
        return stats?.Stale ?? (await ListedAsync(context, ct).ConfigureAwait(false))?.Stale ?? 0;
    }

    /// <summary>The hub's rendering differs from the file, byte for byte.</summary>
    public async Task<bool> GetDiffersAsync(IResolverContext context, CancellationToken ct)
    {
        return stats?.Differs ?? (await ListedAsync(context, ct).ConfigureAwait(false))?.Differs ?? false;
    }

    private async Task<CardListItem?> ListedAsync(IResolverContext context, CancellationToken ct)
    {
        return listed ??
               (await MemoryRequest.Of(context).CardsAsync(scope, ct).ConfigureAwait(false)).GetValueOrDefault(card.Id);
    }

    [NodeResolver]
    public static Task<MemoryCardNode?> GetAsync(long id)
    {
        _ = id; // no scope: no read
        return Task.FromResult<MemoryCardNode?>(null);
    }
}

/// <summary>A card's counts read with its own file (<c>cardFile</c>), so no listing of the tree is read for them.</summary>
public sealed record CardStats(int Facts, int Stale, bool Differs);

public sealed record FactOrderKey(bool Stale, DateTimeOffset UpdatedAt, long RowId, int Ordinal)
{
    internal static FactOrderKey Of(FactKey k)
    {
        return new FactOrderKey(k.Stale, k.UpdatedAt, k.Id, k.Ordinal);
    }
}

public sealed record FactEdge(string Cursor, FactNode Node, FactGroup Group, FactOrderKey OrderKey);

/// <summary>A page of the fact list; its total count is <c>factCounts.total</c> of the same filter (one function).</summary>
public sealed class FactConnection(IReadOnlyList<FactEdge> edges, PageInfo pageInfo, FactFilter filter)
{
    public IReadOnlyList<FactEdge> Edges => edges;
    public PageInfo PageInfo => pageInfo;

    public async Task<int> GetTotalCountAsync(IResolverContext context, CancellationToken ct)
    {
        return (await MemoryReads.Memory(context).CountFactsAsync(filter, ct).ConfigureAwait(false)).Total;
    }
}

public sealed record GroupCount(FactGroup Group, int Count);

[GraphQLName("FactCounts")]
public sealed record SiteFactCounts(
    int Total,
    IReadOnlyList<GroupCount> ByGroup,
    int Stale,
    int NeedsCheck,
    int Conflicts,
    int FileOwned,
    int PersonalShown,
    int Retired)
{
    internal static SiteFactCounts Of(FactCounts c)
    {
        return new SiteFactCounts(c.Total,
            [.. Enum.GetValues<FactGroup>().Select(g => new GroupCount(g, c.ByGroup.GetValueOrDefault(g)))],
            c.Stale, c.NeedsCheck, c.Conflicts, c.FileOwned, c.PersonalShown, c.Retired);
    }
}

/// <param name="Matches">The fact matches the screen's filter now.</param>
public sealed record ChangedFact(FactNode Fact, bool Matches, FactGroup Group, FactOrderKey OrderKey);

/// <param name="UntilSeq">The position the answer covers: the next afterSeq.</param>
/// <param name="Truncated">More than 200 facts of the scope changed: refetch the screen.</param>
public sealed record ChangedFacts(IReadOnlyList<ChangedFact> Facts, long UntilSeq, bool Truncated);

public sealed record MemoryCardList(IReadOnlyList<MemoryCardNode> Items, int TotalCount);

[GraphQLName("FactSpan")]
public sealed record SiteFactSpan(FactNode Fact, int FirstLine, int LastLine);

public sealed record RoundTripDiff(int Line, string Expected, string Actual, string Reason);

/// <summary>
///     One card's file as read now, beside the hub's rendering (<see cref="CardFileView" />): the bytes exactly as
///     read, base64.
/// </summary>
public sealed record CardFile(
    MemoryCardNode Card,
    string? BytesBase64,
    string? Sha256,
    long Size,
    bool TooLarge,
    bool Missing,
    string? Unreadable,
    bool HasBom,
    string LineEnding,
    bool EndsWithNewline,
    string? Name,
    string? Type,
    string? Description,
    string Generated,
    bool Equal,
    RoundTripDiff? FirstDifference,
    IReadOnlyList<SiteFactSpan> Spans);

public sealed record UnresolvedItem(string Kind, string Card, int? Line, string Detail);

/// <summary>
///     What the client sends to <c>/auth/stepup/options</c>, verbatim: the client never builds an action or a
///     subject.
/// </summary>
public sealed record StepUpTarget(string Action, string Subject);

public sealed record SimilarPairItem(FactNode A, FactNode B, double Score, StepUpTarget Merge);

public sealed record ImportReview(
    int SourceLines,
    int LinesLanded,
    IReadOnlyList<UnresolvedItem> Unresolved,
    int UnresolvedCount,
    IReadOnlyList<SimilarPairItem> Similar,
    int SimilarCount,
    bool VectorsUsed,
    int Switched,
    int Directories);

internal static class MemoryShapes
{
    public static SiteFreshness Freshness(FactView v)
    {
        return v.ValidTo is not null ? SiteFreshness.Retired : v.IsStale ? SiteFreshness.Check : SiteFreshness.Fresh;
    }

    public static IReadOnlyList<string> Reasons(FactView v)
    {
        return v.IsStale && v.StaleReason is { } reasons
            ? reasons.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
    }

    /// <summary>The fact <paramref name="id" /> as the scope sees it; null for none, or one the scope does not see.</summary>
    public static async Task<FactNode?> FactAsync(FactRowLoader rows, FactScope scope, long? id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (id is not { } fact)
            return null;
        return await rows.LoadAsync(new ScopedFact(scope.Key, fact), ct).ConfigureAwait(false) is { } row
            ? new FactNode(row, scope)
            : null;
    }
}

internal static partial class MemoryLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "source changes of fact {Fact} at {Path}: {Problem}")]
    public static partial void SourceChangesFailed(ILogger logger, string fact, string path, string problem,
        Exception exception);
}