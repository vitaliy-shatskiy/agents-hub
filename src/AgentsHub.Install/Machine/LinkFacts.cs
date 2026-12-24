namespace AgentsHub.Install.Machine;

/// <summary>A null target cannot be read.</summary>
public sealed record LinkFacts(string Path, LinkKind Kind, string? Target);
