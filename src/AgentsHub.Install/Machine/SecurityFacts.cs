namespace AgentsHub.Install.Machine;

/// <param name="Owner">The owner's SID.</param>
/// <param name="Protected">True when the access list does not inherit.</param>
/// <param name="Dacl">The access list in its stored order; null when the entry has none (anyone may do anything).</param>
/// <param name="Sddl">The owner and access list as SDDL, the form the install log's records keep.</param>
public sealed record SecurityFacts(string Owner, bool Protected, IReadOnlyList<AccessEntry>? Dacl, string Sddl);
