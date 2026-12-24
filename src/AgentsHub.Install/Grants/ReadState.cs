namespace AgentsHub.Install.Grants;

/// <summary>What an access list gives the hub account by the list alone.</summary>
/// <param name="Readable">Every right of read is allowed and none of them denied before.</param>
/// <param name="Explicit">The first SID itself has an allow entry of its own (not inherited) with every right of read.</param>
/// <param name="Deny">One line per deny entry of anybody, saying whether it applies to the holder.</param>
public sealed record ReadState(bool Readable, bool Explicit, IReadOnlyList<string> Deny);
