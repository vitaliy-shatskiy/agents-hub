using AgentsHub.Memory.Domain;

namespace AgentsHub.Memory;

/// <summary>Where a fact of a scope comes from, in table order (D108).</summary>
/// <remarks>
/// <see cref="Own"/>: the project's facts and project-less facts in its directories' cards. <see cref="Organisation"/>: the organisation's
/// other project-less facts. <see cref="Personal"/>: the personal <c>user</c> and <c>feedback</c> facts a work project sees.
/// <see cref="Everywhere"/>: personal facts of no project and no card.
/// </remarks>
public enum FactGroup
{
    Own,
    Organisation,
    Personal,
    Everywhere
}

/// <summary>The order of the site's fact list: stale first, or the card's file order (only with a card).</summary>
public enum FactOrder
{
    StaleFirst,
    CardOrder
}

/// <summary>The site's fact filter.</summary>
/// <remarks><c>Text</c> is a full-text filter that keeps the order; <c>Ids</c> null = every fact.</remarks>
public sealed record FactFilter(
    OrgScope Scope,
    long? CardId = null,
    IReadOnlyList<FactType>? Types = null,
    bool StaleOnly = false,
    bool NeedsCheckOnly = false,
    bool ConflictsOnly = false,
    bool FileOwnedOnly = false,
    bool IncludePersonal = true,
    bool IncludeRetired = false,
    string? Text = null,
    IReadOnlyList<long>? Ids = null);

/// <summary>A row's place: stale-first = (Group, Stale desc, UpdatedAt desc, Id desc); card order = (Ordinal, Id).</summary>
public sealed record FactKey(int Group, bool Stale, DateTimeOffset UpdatedAt, long Id, int Ordinal);

/// <summary>One fact of the site's list.</summary>
/// <param name="NeedsCheck">Its registered check failed, is overdue or never ran (D143).</param>
/// <param name="FileOwned">A card of it is in a shadow directory, <paramref name="FileOwnedPath"/> (D92).</param>
/// <param name="HasConflict">An open back-flow conflict names it.</param>
public sealed record FactRow(
    FactView Fact,
    FactGroup Group,
    bool NeedsCheck,
    bool FileOwned,
    string? FileOwnedPath,
    bool HasConflict,
    IReadOnlyList<string> CardSlugs,
    FactKey Key)
{
    /// <summary>The cards that show the fact and the scope sees; every card, path and flag of the row is of these.</summary>
    public IReadOnlyList<long> SiteCardIds { get; init; } = [];
}

public sealed record FactSlice(IReadOnlyList<FactRow> Rows, bool HasMore);

/// <summary>The counts of one filter, shared by the footer, the tree counters and the chips.</summary>
/// <remarks><c>ByGroup</c> sums to <c>Total</c>; each chip count is what that chip would leave with the other filters as they are.</remarks>
public sealed record FactCounts(
    int Total,
    IReadOnlyDictionary<FactGroup, int> ByGroup,
    int Stale,
    int NeedsCheck,
    int Conflicts,
    int FileOwned,
    int PersonalShown,
    int Retired);