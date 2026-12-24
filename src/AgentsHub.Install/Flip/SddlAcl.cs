namespace AgentsHub.Install.Flip;

/// <summary>Present false = no access list, which gives everybody every right. Control holds the flags as written.</summary>
internal sealed record SddlAcl(bool Present, bool Protected, string Control, IReadOnlyList<SddlAce> Aces);
