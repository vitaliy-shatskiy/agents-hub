namespace AgentsHub.Memory;

/// <summary>A fact change for the capsule's <c>changed</c> section (D82).</summary>
/// <param name="StaleReason">A stale row's raw reason, kept out of <c>What</c> so the caller redacts it for its scope; else null.</param>
public sealed record FactChange(
    long Seq,
    string DisplayId,
    string What,
    string? By,
    DateTimeOffset At,
    string? StaleReason = null)
{
    /// <summary><c>What</c> plus, on a stale row, its reason redacted before it is cut (the cut could split a path).</summary>
    public string Said(Func<string?, string?> redact)
    {
        ArgumentNullException.ThrowIfNull(redact);
        return StaleReason is null ? What : What + MemoryService.ReasonSuffix(redact(StaleReason));
    }
}
