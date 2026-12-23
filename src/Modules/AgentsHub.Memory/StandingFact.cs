namespace AgentsHub.Memory;

/// <summary>A standing fact as a capsule shows it; <paramref name="IsStale"/>: shown with <c>check:</c>.</summary>
public sealed record StandingFact(long Id, string DisplayId, string Text, bool IsStale);
