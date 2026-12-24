using AgentsHub.Storage;

namespace AgentsHub.Atlas;

/// <summary>
///     A session section's organisation: the slot's, or a stricter one a work term in words names (Memory:WorkTerms).
/// </summary>
/// <exception cref="RefusedException">A term names an organisation the hub does not hold.</exception>
public delegate long SessionOrgRule(long slotOrg, string words);
