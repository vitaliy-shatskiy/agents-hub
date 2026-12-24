namespace AgentsHub.Install.Machine;

/// <summary>A null image cannot be read.</summary>
public sealed record ProcessFacts(int Id, DateTimeOffset StartedUtc, string? ImagePath);
