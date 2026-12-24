namespace AgentsHub.Graph;

/// <summary>A page of HandEdgeActivity, newest first; More: older rows may follow.</summary>
/// <param name="ScannedTo">The oldest change row scanned, where the next page reads from when this one is
///     empty.</param>
public sealed record HandEdgeActivityPage(IReadOnlyList<HandEdgeActivity> Items, bool More, long? ScannedTo = null);
