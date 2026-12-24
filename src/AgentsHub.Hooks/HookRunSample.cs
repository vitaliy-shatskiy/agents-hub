namespace AgentsHub.Hooks;

/// <summary>
///     What a hook run's journal row takes from the machine at its end: the process's start, its CPU milliseconds and the
///     machine's CPU load in percent since the run began; null where unreadable.
/// </summary>
public sealed record HookRunSample(DateTime? ProcessStartUtc, double? CpuMs, double? Load);
