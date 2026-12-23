using System.Security.Claims;
using AgentsHub.Memory;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Persistence;
using AgentsHub.Site;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using HotChocolate.Types.Relay;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The site's fact writes, all through <see cref="MemoryActions" /> (the pipe's code). A text write names the view's
///     scope and the fact must be visible from it, else <c>NOT_FOUND</c>. A stale revision is <c>CONFLICT</c>, with
///     <c>successor</c> when the fact was reworded. Owner-only writes prove the owner by the signed-in session.
/// </summary>
[ExtendObjectType(OperationTypeNames.Mutation)]
public sealed class FactMutations
{
    public const string SameText = "nothing changes: the text is the same";

    private const string FactEntity = "fact";

    public async Task<FactWrite> UpdateFactAsync([ID("Fact")] string id, long revision, FactPatchInput patch,
        FactScopeInput scope,
        [Service] ISiteChangeContext site, FactRowLoader rows, IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(patch);
        var target = await WritableAsync(id, revision, scope, context, ct).ConfigureAwait(false);
        return await WriteTextAsync(target, site, rows, context,
                new FactPatch(patch.Text, patch.Why, patch.HowToApply, patch.Kind), revision, ct)
            .ConfigureAwait(false);
    }

    /// <summary>The dialog form of an edit (D150): a new wording; refused when text, why and how are the current ones.</summary>
    public async Task<FactWrite> SupersedeFactAsync([ID("Fact")] string id, long revision, string text, string? why,
        string? howToApply,
        FactScopeInput scope, [Service] ISiteChangeContext site, FactRowLoader rows, IResolverContext context,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(text);
        // the revision (and a fact closed out meanwhile) first: a stale read is a CONFLICT naming the successor, never "nothing changes"
        var target = await WritableAsync(id, revision, scope, context, ct).ConfigureAwait(false);
        var now = target.Now;
        if (Same(text, now.Text) && Same(why ?? now.Why, now.Why) && Same(howToApply ?? now.HowToApply, now.HowToApply))
            throw new RefusedException(SameText);
        return await WriteTextAsync(target, site, rows, context, new FactPatch(text, why, howToApply), revision, ct)
            .ConfigureAwait(false);
    }

    public async Task<RetiredFact> RetireFactAsync([ID("Fact")] string id, long revision, string? reason,
        FactScopeInput scope,
        [Service] ISiteChangeContext site, FactRowLoader rows, IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(site);
        var actions = Actions(context);
        var (r, resolved, from, _) = await WritableAsync(id, revision, scope, context, ct).ConfigureAwait(false);
        var left = await RevisionedAsync(() => actions.RetireFactAsync(r, reason, revision, from, site.Current, ct), r,
                resolved, context, ct)
            .ConfigureAwait(false);
        MemoryRequest.Written(context);
        // committed: answered in the caller's scope (architecture 8.1, V4), naming only the cards it sees (V3)
        var seen = await SiteScopes.OfAsync(resolved, context, ct).ConfigureAwait(false);
        return new RetiredFact(await AnswerAsync(rows, r.Id, resolved, context, ct).ConfigureAwait(false),
            [.. left.Where(p => seen.PathOf(p) is not null)]);
    }

    /// <summary>
    ///     Someone looked at the fact: the stale mark cleared, verified now; allowed on a file-owned fact (it changes no
    ///     wording).
    /// </summary>
    public async Task<FactNode> MarkFactVerifiedAsync([ID("Fact")] string id, [Service] ISiteChangeContext site,
        FactRowLoader rows,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(site);
        var actions = Actions(context);
        var r = FactRef.Parse(id);
        await actions.MarkVerifiedAsync(r, site.Current, ct).ConfigureAwait(false);
        MemoryRequest.Written(context);
        return await AnswerAsync(rows, r.Id, null, context, ct).ConfigureAwait(false);
    }

    /// <summary>Runs the fact's registered check now; allowed on a file-owned fact.</summary>
    public async Task<CheckRun> RunFactCheckAsync([ID("Fact")] string id, [Service] ISiteChangeContext site,
        FactRowLoader rows,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(site);
        var actions = Actions(context);
        var r = FactRef.Parse(id);
        var outcome = await actions.RunCheckAsync(r, site.Current, ct).ConfigureAwait(false);
        MemoryRequest.Written(context);
        return new CheckRun(outcome.Holds, outcome.Detail,
            await AnswerAsync(rows, r.Id, null, context, ct).ConfigureAwait(false), outcome.Ran);
    }

    /// <summary>Owner only, no fresh passkey: closes a back-flow conflict (D149).</summary>
    public async Task<ConflictResolution> ResolveConflictAsync([ID("FactConflict")] long id, ConflictKeep keep,
        long revision, ClaimsPrincipal user,
        [Service] ISiteChangeContext site, FactRowLoader rows, IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(site);
        var actions = Actions(context);
        var choice = keep switch
        {
            ConflictKeep.Database => ConflictChoice.UseDatabase,
            ConflictKeep.RetireAgain => ConflictChoice.RetireAgain,
            _ => ConflictChoice.KeepFile
        };
        // the conflict's own card, the one card of the answer a caller may be shown: the write names no scope (architecture 8.1, V3, V4)
        var own = await context.Services.GetRequiredService<HubReader>().ReadAsync<MemoryDbContext, string?>(
            async (db, c) =>
                await (from k in db.Conflicts
                       where k.Id == id
                       join card in db.Cards on k.CardId equals card.Id
                       select card.RealPath)
                    .FirstOrDefaultAsync(c).ConfigureAwait(false), ct).ConfigureAwait(false);
        var (fact, notWritten) = await actions
            .ResolveConflictAsync(SignedIn(user), id, choice, revision, site.Current, ct).ConfigureAwait(false);
        MemoryRequest.Written(context);
        var named = notWritten.Where(s => string.Equals(s.Path, own, StringComparison.OrdinalIgnoreCase))
            .Select(s => $"{s.Path}: {s.Reason}").ToList();
        if (notWritten.Count > named.Count)
            named.Add($"{notWritten.Count - named.Count} other card files of the fact were not rewritten");
        return new ConflictResolution(
            fact is null ? null : await AnswerAsync(rows, fact.Id, null, context, ct).ConfigureAwait(false), named);
    }

    /// <summary>The import review's Keep: the pair is recorded as kept apart; owner only, no step-up (it writes no fact).</summary>
    public async Task<bool> KeepSimilarPairAsync([ID("Fact")] string a, [ID("Fact")] string b, ClaimsPrincipal user,
        [Service] ISiteChangeContext site,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(site);
        var actions = Actions(context);
        await actions.DismissSimilarAsync(SignedIn(user), FactRef.Parse(a), FactRef.Parse(b), site.Current, ct)
            .ConfigureAwait(false);
        return true;
    }

    /// <summary>Runs the back-flow over this card now, even for content already read; any caller may ping it, so no step-up.</summary>
    public async Task<CardRead> ReadCardFileAsync([ID("MemoryCard")] long card, FactScopeInput scope,
        [Service] ISiteChangeContext site, FactRowLoader rows,
        CardByIdLoader cardsById, IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(site);
        var actions = Actions(context);
        var cards = MemoryReads.Service<IMemoryCards>(context.Services);
        var resolved = await FactScope.OfAsync(scope, context, ct).ConfigureAwait(false);
        var seen = await cards.CardFileAsync(card, resolved.Scope, ct).ConfigureAwait(false);
        var pass = await actions.ReadCardFileAsync(seen.RealPath, site.Current, ct).ConfigureAwait(false);
        MemoryRequest.Written(context);
        var file = await new MemoryQueries().GetCardFileAsync(card, scope, rows, cardsById, context, ct)
            .ConfigureAwait(false);
        return new CardRead(file, pass.Updated + pass.Inserted + pass.Retired > 0);
    }

    private static async Task<FactWrite> WriteTextAsync(
        (FactRef Fact, FactScope Scope, ProjectView? From, FactView Now) target, ISiteChangeContext site,
        FactRowLoader rows, IResolverContext context, FactPatch patch, long revision, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(site);
        var actions = Actions(context);
        var (r, resolved, from, _) = target;
        var updated = await RevisionedAsync(() => actions.UpdateFactAsync(r, patch, revision, from, site.Current, ct),
                r, resolved, context, ct)
            .ConfigureAwait(false);
        MemoryRequest.Written(context);
        // committed: a fact moved out of the caller's scope answers bare (architecture 8.1, V4), never NOT_FOUND for a write that happened
        var fact = await AnswerAsync(rows, updated.Id, resolved, context, ct).ConfigureAwait(false);
        return new FactWrite(fact,
            updated.Id == r.Id ? null : await AnswerAsync(rows, r.Id, resolved, context, ct).ConfigureAwait(false));
    }

    /// <summary>
    ///     The fact a text write names, the view's scope, its project and the fact as it stands: the fact must be visible from
    ///     the
    ///     scope (as every read), still live, and at the revision the caller read.
    /// </summary>
    /// <exception cref="NotFoundException">The scope does not see the fact, or there is none.</exception>
    /// <exception cref="GraphQLException">
    ///     <c>CONFLICT</c>: closed out (superseded, merged or retired) or at another revision, with
    ///     <c>successor</c> when the scope sees a live one.
    /// </exception>
    private static async Task<(FactRef Fact, FactScope Scope, ProjectView? From, FactView Now)> WritableAsync(string id,
        long revision, FactScopeInput scope,
        IResolverContext context, CancellationToken ct)
    {
        var memory = MemoryReads.Memory(context);
        var r = FactRef.Parse(id);
        var resolved = await FactScope.OfAsync(scope, context, ct).ConfigureAwait(false);
        if ((await memory.VisibleFactsAsync([r.Id], resolved.Scope, ct).ConfigureAwait(false)).Count == 0)
            throw new NotFoundException($"{r} does not exist or this scope does not see it");
        var now = await memory.GetFactAsync(r, ct).ConfigureAwait(false);
        // the module's retire of a retired fact changes nothing, so a closed-out fact takes no write
        if (now.ValidTo is not null || now.Revision != revision)
            throw await ConflictAsync(new ConcurrencyConflictException(FactEntity, r.Id, currentRevision: now.Revision),
                r, resolved, context, ct,
                now.ValidTo is not null).ConfigureAwait(false);
        var from = resolved.Scope.ProjectId is { } pid
            ? (await TaskScopes.Of(context).ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p => p.Id == pid)
            : null;
        return (r, resolved, from, now);
    }

    /// <summary>
    ///     A stale revision as <c>CONFLICT</c>; when the fact was reworded meanwhile, <c>successor</c> names its live
    ///     successor (one
    ///     the scope sees).
    /// </summary>
    private static async Task<T> RevisionedAsync<T>(Func<Task<T>> write, FactRef r, FactScope scope,
        IResolverContext context, CancellationToken ct)
    {
        try
        {
            return await write().ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException c)
        {
            throw await ConflictAsync(c, r, scope, context, ct).ConfigureAwait(false);
        }
    }

    /// <param name="closedOut">
    ///     The fact is closed out: <c>closedOut</c> says how (<c>superseded</c> - it has successors - or <c>retired</c>), so
    ///     a client stops resending (the revision it would resend with is the current one).
    /// </param>
    private static async Task<GraphQLException> ConflictAsync(ConcurrencyConflictException c, FactRef r,
        FactScope scope, IResolverContext context, CancellationToken ct,
        bool closedOut = false)
    {
        var memory = MemoryReads.Memory(context);
        var chain = await memory.FactChainAsync(r, FactNode.MaxChain, ct).ConfigureAwait(false);
        var error = ErrorBuilder.New().SetMessage(c.Message).SetCode("CONFLICT").SetExtension("entity", c.Entity)
            .SetExtension("id", c.Id)
            .SetExtension("revision", c.CurrentRevision);
        if (closedOut)
            error.SetExtension("closedOut", chain.Newer.Count > 0 ? "superseded" : "retired");
        // the live successor, when the scope sees it
        if (chain.Newer.LastOrDefault(f => f.ValidTo is null) is { } live
            && (await memory.VisibleFactsAsync([live.Id], scope.Scope, ct).ConfigureAwait(false)).Count > 0)
            error.SetExtension("successor", live.DisplayId);
        return new GraphQLException(error.Build());
    }

    private static async Task<FactNode> RequiredAsync(FactRowLoader rows, FactScope scope, long id,
        CancellationToken ct)
    {
        return await MemoryShapes.FactAsync(rows, scope, id, ct).ConfigureAwait(false) ??
               throw new NotFoundException($"{new FactRef(id)} does not exist");
    }

    /// <summary>
    ///     architecture 8.1, V4: the written fact as the caller's scope sees it; one moved out of it, or a write that names no scope
    ///     (<paramref name="caller" /> null), answers bare (<see cref="FactNode.MovedOut" />).
    /// </summary>
    internal static async Task<FactNode> AnswerAsync(FactRowLoader rows, long id, FactScope? caller,
        IResolverContext context, CancellationToken ct)
    {
        if (caller is not null && await MemoryShapes.FactAsync(rows, caller, id, ct).ConfigureAwait(false) is { } seen)
            return seen;
        return (await OwnAsync(rows, id, context, ct).ConfigureAwait(false)).Bare();
    }

    /// <summary>The fact as its own scope sees it (its project's, else its organisation's): read only to answer bare.</summary>
    private static async Task<FactNode> OwnAsync(FactRowLoader rows, long id, IResolverContext context,
        CancellationToken ct)
    {
        var v = await MemoryReads.Memory(context).GetFactAsync(new FactRef(id), ct).ConfigureAwait(false);
        var own = v.ProjectId is { } p ? FactScope.FromKey($"p:{p}") : FactScope.FromKey($"o:{v.OrgId}");
        return await RequiredAsync(rows, own, id, ct).ConfigureAwait(false);
    }

    private static MemoryActions Actions(IResolverContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return MemoryReads.Service<MemoryActions>(context.Services);
    }

    /// <summary>The owner proof of the site: its signed-in session, from the cookie's claim (never a request argument).</summary>
    private static OwnerProof.SignedIn SignedIn(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new OwnerProof.SignedIn(SiteHosting.Session(user) ?? "");
    }

    private static bool Same(string? a, string? b)
    {
        return string.Equals(string.IsNullOrEmpty(a) ? null : a, string.IsNullOrEmpty(b) ? null : b,
            StringComparison.Ordinal);
    }
}

/// <summary>A conflict's kind and the choices it offers.</summary>
[ExtendObjectType(typeof(FactConflictNode))]
public sealed class FactConflictChoices
{
    public IReadOnlyList<ConflictKeep> GetChoices([Parent] FactConflictNode conflict)
    {
        return Kind(conflict) switch
        {
            "both" => [ConflictKeep.File, ConflictKeep.Database],
            "hub-retired" => [ConflictKeep.File, ConflictKeep.RetireAgain],
            _ => [ConflictKeep.File]
        };
    }

    /// <summary><c>both</c>, <c>hub-retired</c>, <c>file-dropped</c> or <c>content-kept</c>.</summary>
    public string GetKind([Parent] FactConflictNode conflict)
    {
        return Kind(conflict);
    }

    private static string Kind(FactConflictNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return (node.Conflict.HubFactId, node.Conflict.FileFactId) switch
        {
            (not null, not null) => "both",
            (null, not null) => "hub-retired",
            (not null, null) => "file-dropped",
            _ => "content-kept"
        };
    }
}
