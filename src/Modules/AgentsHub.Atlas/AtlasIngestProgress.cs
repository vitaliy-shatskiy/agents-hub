namespace AgentsHub.Atlas;

/// <summary>Filled as an ingest writes: what a generation records when the push fails midway.</summary>
public sealed class AtlasIngestProgress
{
    private readonly Dictionary<long, AtlasOrgCounts> _perOrg = [];
    private readonly Dictionary<(long Org, string Source), AtlasOrgCounts> _perSource = [];

    /// <summary>Counts per organisation; a refused slot counts its organisation with zeros.</summary>
    public IReadOnlyDictionary<long, AtlasOrgCounts> PerOrg => _perOrg;

    public IReadOnlyDictionary<(long Org, string Source), AtlasOrgCounts> PerSource => _perSource;

    public int Refused { get; internal set; }

    public bool Wrote { get; internal set; }

    internal void Count(long org, AtlasOrgCounts counts, string source)
    {
        _perOrg[org] = _perOrg.GetValueOrDefault(org, AtlasOrgCounts.Zero).Plus(counts);
        _perSource[(org, source)] = _perSource.GetValueOrDefault((org, source), AtlasOrgCounts.Zero).Plus(counts);
    }
}
