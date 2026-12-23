namespace AgentsHub.Install.Upgrade;

/// <summary>A null <paramref name="Failure" /> is a pass.</summary>
public sealed record StepResult(IReadOnlyList<string> Lines, string? Failure = null);
