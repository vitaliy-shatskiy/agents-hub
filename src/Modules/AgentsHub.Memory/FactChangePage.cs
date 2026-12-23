namespace AgentsHub.Memory;

/// <summary>Fact changes and whether older ones were left out.</summary>
/// <param name="ScannedTo">The site feed only: the oldest change row scanned, where the next page starts; null elsewhere.</param>
public sealed record FactChangePage(IReadOnlyList<FactChange> Changes, bool More, long? ScannedTo = null);
