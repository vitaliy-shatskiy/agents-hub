namespace AgentsHub.Atlas.Probe;

/// <summary>A local account; Read false = the lookup failed, so not even its absence is known.</summary>
public sealed record ProbedAccount(string Name, bool? Enabled, string? Description, bool Read = true);
