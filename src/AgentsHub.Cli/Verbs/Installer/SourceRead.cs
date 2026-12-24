using AgentsHub.Install.Plan;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>Exactly one of the two is set.</summary>
public sealed record SourceRead(SourceFacts? Source, string? Blocked);
