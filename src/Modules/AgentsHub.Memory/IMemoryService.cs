using AgentsHub.Storage;
using AgentsHub.Ubt;

namespace AgentsHub.Memory;

/// <summary>The Memory module: facts, their cards and their history. A fact is retired, never deleted (D67).</summary>
/// <remarks>
/// Refusals throw <see cref="RefusedException"/>, unknown references <see cref="NotFoundException"/>, a stale revision
/// <see cref="ConcurrencyConflictException"/>. In a shadow directory (D92) the files are the truth: adds, updates and retires of its
/// cards' facts are refused; marks, verifications and merges are allowed, since they change no wording.
/// Every add and text update runs the work-term check: a hit makes the fact work-class.
/// </remarks>
public interface IMemoryService
{
    /// <exception cref="RefusedException">Text empty or longer than 3 lines, an unknown card or check, or a shadow-phase card.</exception>
    Task<FactView> AddFactAsync(NewFact f, ChangeContext ctx, CancellationToken ct);

    /// <summary>With <paramref name="refuseTwin"/>, refuses when a live fact of the same organisation has the same normalised words.</summary>
    /// <remarks>Checked inside the write, so two concurrent adds cannot both land.</remarks>
    /// <exception cref="RefusedException">As for the plain add, or the twin exists.</exception>
    Task<FactView> AddFactAsync(NewFact f, bool refuseTwin, ChangeContext ctx, CancellationToken ct);

    /// <summary>The organisation an add would store <paramref name="f"/> in, and that organisation's oldest live fact with the same normalised words. Writes nothing.</summary>
    Task<FactTarget> AddTargetAsync(NewFact f, CancellationToken ct);

    /// <summary>The embedding text of every live fact of the organisation (the duplicate check's document frequencies).</summary>
    Task<IReadOnlyList<string>> LiveTextsAsync(long orgId, CancellationToken ct);

    /// <summary>
    ///     A new text, why or how retires the fact and writes one that supersedes it in the same transaction, in the same
    ///     cards at
    ///     the same positions; other fields change in place.
    /// </summary>
    Task<FactView> UpdateFactAsync(FactRef r, FactPatch p, long expectedRevision, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>Sets <c>ValidTo</c> and removes the fact from its cards; retiring a retired fact changes nothing.</summary>
    Task RetireFactAsync(FactRef r, string? reason, ChangeContext ctx, CancellationToken ct);

    /// <summary>As the plain retire, checking the caller's revision in the transaction.</summary>
    /// <exception cref="ConcurrencyConflictException">The revision is not <paramref name="expectedRevision"/>.</exception>
    Task RetireFactAsync(FactRef r, string? reason, long expectedRevision, ChangeContext ctx, CancellationToken ct);

    Task<FactView> GetFactAsync(FactRef r, CancellationToken ct);

    Task<FactPage> ListFactsAsync(FactQuery q, CancellationToken ct);

    /// <summary>The live standing facts the scope sees, by id, at most <paramref name="limit"/> (1 to 200), and how many more there are.</summary>
    /// <exception cref="NotFoundException">The scope's project or organisation does not exist.</exception>
    Task<StandingFacts> StandingFactsAsync(OrgScope scope, int limit, CancellationToken ct);

    /// <summary>Which of the facts are shown with <c>check:</c> though no source marked them stale, each with when it aged.</summary>
    /// <remarks>Past expiry, a named fact changed, or unused and uncited (<c>FactAging</c>). Writes nothing.</remarks>
    Task<IReadOnlyDictionary<long, DateTimeOffset>> AgedAsync(IReadOnlyCollection<long> factIds, CancellationToken ct);

    Task<string?> SessionGoalAsync(string sessionKey, CancellationToken ct);

    /// <summary>The site's fact list, keyset-paged, <paramref name="first"/> 1 to 100; card order needs a card.</summary>
    /// <exception cref="RefusedException">A bad page size or card order.</exception>
    /// <exception cref="NotFoundException">The scope's project or organisation does not exist.</exception>
    Task<FactSlice> QueryFactsAsync(FactFilter filter, FactOrder order, FactKey? after, int first,
        CancellationToken ct);

    /// <summary>The counts of <paramref name="filter"/>, from the same rows <see cref="QueryFactsAsync"/> pages through.</summary>
    Task<FactCounts> CountFactsAsync(FactFilter filter, CancellationToken ct);

    /// <summary>The fact's change-log rows, newest first, <paramref name="first"/> 1 to 20.</summary>
    Task<FactHistoryPage> FactHistoryAsync(FactRef r, int first, long? beforeSeq, CancellationToken ct);

    /// <summary>The facts <paramref name="r"/> superseded, oldest first, and its successors up to the live one; <paramref name="cap"/> 1 to 20.</summary>
    Task<FactChain> FactChainAsync(FactRef r, int cap, CancellationToken ct);

    /// <summary>The facts touched by change-log rows in (<paramref name="afterSeq"/>, <paramref name="untilSeq"/>], about <paramref name="cap"/> ids at most.</summary>
    Task<ChangedFactIds> ChangedFactIdsAsync(long afterSeq, long untilSeq, int cap, CancellationToken ct);

    /// <summary>Closes a back-flow conflict by a choice (D149), checking its revision. Returns the fact that stands, if any.</summary>
    /// <exception cref="RefusedException">Resolved already, a choice the row does not offer, or a card whose file is the truth.</exception>
    Task<FactView?> ResolveConflictAsync(long conflictId, ConflictChoice choice, long expectedRevision,
        ChangeContext ctx, CancellationToken ct);

    /// <summary>Records the pair as reviewed and kept apart; recording it again writes nothing.</summary>
    Task DismissSimilarAsync(FactRef a, FactRef b, ChangeContext ctx, CancellationToken ct);

    /// <summary>Which of <paramref name="pairs"/> (either order) were kept apart, as given.</summary>
    Task<IReadOnlyList<(long A, long B)>> DismissedPairsAsync(IReadOnlyList<(long A, long B)> pairs,
        CancellationToken ct);

    /// <summary>Which of the facts the scope sees, retired ones included. Asked before a fact's text or label leaves the hub.</summary>
    /// <exception cref="NotFoundException">The scope's project or organisation does not exist.</exception>
    Task<IReadOnlyList<long>> VisibleFactsAsync(IReadOnlyList<long> factIds, OrgScope scope, CancellationToken ct);

    /// <summary>The activity feed: change rows of the facts the scope sees, checked before a row is said, newest first.</summary>
    /// <exception cref="NotFoundException">The scope's project or organisation does not exist.</exception>
    Task<FactChangePage> FactActivityAsync(OrgScope scope, long? beforeSeq, int limit, CancellationToken ct);

    /// <summary>The cards a directory of the scope shows and whose every fact, live or closed, the scope sees (architecture 8.1). The site's reads only.</summary>
    /// <exception cref="NotFoundException">The scope's project or organisation does not exist.</exception>
    Task<IReadOnlyList<long>> SiteCardsAsync(IReadOnlyCollection<long>? cardIds, OrgScope scope, CancellationToken ct);

    /// <summary><see cref="SiteCardsAsync"/> for every card plus every card's real path, using the organisations and projects already read.</summary>
    /// <exception cref="NotFoundException">The scope is not among <paramref name="orgs"/> and <paramref name="projects"/>.</exception>
    Task<SiteCardSet> SiteCardSetAsync(OrgScope scope, IReadOnlyList<OrgView> orgs, IReadOnlyList<ProjectView> projects,
        CancellationToken ct);

    /// <summary>The fact as of <paramref name="at"/> from its change log; null before it existed.</summary>
    Task<FactView?> FactAsOfAsync(FactRef r, DateTimeOffset at, CancellationToken ct);

    /// <summary>Marks facts stale with a reason (D95); reasons accumulate, one per source, so one source cannot clear another's.</summary>
    /// <remarks>A superseded id marks its live successor; an unknown id is skipped.</remarks>
    Task MarkStaleAsync(IReadOnlyList<long> factIds, string reason, ChangeContext ctx, CancellationToken ct);

    /// <summary>Someone looked at the fact: clears the stale and changed-source marks and sets <c>VerifiedAt</c>.</summary>
    Task MarkVerifiedAsync(long factId, DateTimeOffset at, ChangeContext ctx, CancellationToken ct);

    /// <summary>A check held: sets <c>VerifiedAt</c> and clears only the reasons a check set.</summary>
    Task MarkCheckedAsync(long factId, DateTimeOffset at, ChangeContext ctx, CancellationToken ct);

    /// <summary>Gives live facts without a check the default one. Without <paramref name="write"/> it only counts. Runs no check.</summary>
    /// <exception cref="RefusedException"><paramref name="write"/> by an agent other than <c>owner</c>, or no check registry.</exception>
    Task<CheckBackfill> BackfillChecksAsync(bool write, ChangeContext ctx, CancellationToken ct);

    /// <summary>Merges <paramref name="drop"/> into <paramref name="keep"/> (D96); each card keeps its wording.</summary>
    /// <remarks>Only the <c>owner</c> agent, a field set from the caller's identity, never from the request. Writes no file.</remarks>
    /// <exception cref="RefusedException">Not the owner, different organisations, types or projects, a retired fact, or a self-merge.</exception>
    Task MergeFactsAsync(FactRef keep, FactRef drop, ChangeContext ctx, CancellationToken ct);

    /// <summary>Full-text search of live facts: every term, matched literally, best first; <paramref name="limit"/> 1 to 50.</summary>
    /// <exception cref="NotFoundException">The scope's project or organisation does not exist.</exception>
    Task<IReadOnlyList<FactHit>> SearchFactsAsync(string query, OrgScope scope, int limit, CancellationToken ct);

    Task<FactSearchPage> SearchFactsPageAsync(string query, OrgScope scope, int limit, CancellationToken ct);

    /// <summary>The live ones among the facts that the scope's search would show: hybrid find scopes vector and graph hits with it.</summary>
    Task<IReadOnlyList<FactHit>> FactsInScopeAsync(IReadOnlyList<long> factIds, OrgScope scope, CancellationToken ct);

    /// <summary>Stale reasons by id (null: not stale). No scope check: pass only facts already known to be visible.</summary>
    Task<IReadOnlyDictionary<long, string?>> StaleReasonsAsync(IReadOnlyList<long> factIds, CancellationToken ct);

    /// <summary>Fact changes visible to the project after <paramref name="afterSeq"/>, newest first.</summary>
    Task<IReadOnlyList<FactChange>> ChangesForProjectAsync(long projectId, long afterSeq, int limit,
        CancellationToken ct);

    /// <summary><see cref="ChangesForProjectAsync"/> up to <paramref name="upToSeq"/>, also telling whether older changes were left out.</summary>
    Task<FactChangePage> ChangesPageForProjectAsync(long projectId, long afterSeq, long upToSeq, int limit,
        CancellationToken ct);

    /// <summary>The newest change position after <paramref name="afterSeq"/> of any fact the project sees; 0 when none.</summary>
    Task<long> NewestFactSeqAsync(long projectId, long afterSeq, CancellationToken ct);
}