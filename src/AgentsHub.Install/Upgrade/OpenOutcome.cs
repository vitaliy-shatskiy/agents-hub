namespace AgentsHub.Install.Upgrade;

/// <summary>A non-null failure leaves the open unfinished.</summary>
public sealed record OpenOutcome(IReadOnlyList<string> Lines, string? Failure);
