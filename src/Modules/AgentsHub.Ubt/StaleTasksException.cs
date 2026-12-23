namespace AgentsHub.Ubt;

public sealed record StaleTask(long Id, string DisplayId, long CurrentRevision);

/// <summary>Tasks of a bulk write are not at the revision the caller saw; nothing was written.</summary>
public sealed class StaleTasksException(IReadOnlyList<StaleTask> stale)
    : Exception($"{stale.Count} tasks changed meanwhile")
{
    public IReadOnlyList<StaleTask> Stale { get; } = stale;
}