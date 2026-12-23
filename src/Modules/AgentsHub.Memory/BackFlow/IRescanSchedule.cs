namespace AgentsHub.Memory.BackFlow;

/// <summary>
///     Whether a periodic rescan is in effect: a flipped directory needs one (
///     <see cref="MemoryDirectories.FlipAsync" />).
/// </summary>
public interface IRescanSchedule
{
    /// <summary>Null when a <see cref="MemoryRescanJob" /> runs; else why not, for the flip's refusal.</summary>
    Task<string?> MissingAsync(CancellationToken ct);
}
