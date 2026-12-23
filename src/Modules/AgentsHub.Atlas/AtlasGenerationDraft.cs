namespace AgentsHub.Atlas;

/// <summary>
/// A generation to record. Uncounted organisations were read for without counts of their own. CardSlots are the
/// counts of slots parsed from memory cards, already inside PerOrg; a scope that does not see a card subtracts them.
/// </summary>
public sealed record AtlasGenerationDraft(
    string By,
    DateTimeOffset StartedAt,
    IReadOnlyDictionary<long, AtlasOrgCounts> PerOrg,
    int Problems,
    int Notes,
    IReadOnlyList<long>? Uncounted = null,
    IReadOnlyCollection<AtlasView>? Views = null,
    IReadOnlyDictionary<(long Org, string Source), AtlasOrgCounts>? CardSlots = null);
