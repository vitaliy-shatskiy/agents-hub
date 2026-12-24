namespace AgentsHub.Atlas;

/// <summary>
/// What an ingest changed. A refused slot does not stop the others. A dropped slot counts under the strictest
/// organisation of what it held.
/// </summary>
public sealed record AtlasIngestResult(
    int Slots,
    int Added,
    int Removed,
    int Dropped,
    IReadOnlyList<string> Errors,
    IReadOnlyDictionary<long, AtlasOrgCounts>? PerOrg = null)
{
    public int AttrsChanged => PerOrg?.Values.Sum(c => c.AttrsChanged) ?? 0;
}
