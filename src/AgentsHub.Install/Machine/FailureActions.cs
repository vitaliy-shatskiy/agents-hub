namespace AgentsHub.Install.Machine;

/// <summary>Restart delays in failure order; the failure count resets after the period.</summary>
public sealed record FailureActions(IReadOnlyList<TimeSpan> RestartDelays, TimeSpan ResetPeriod);
