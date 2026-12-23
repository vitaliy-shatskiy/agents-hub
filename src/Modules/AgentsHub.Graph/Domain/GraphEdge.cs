using AgentsHub.Storage;

namespace AgentsHub.Graph.Domain;

/// <summary>
/// A graph edge (D84). Work-class when either end is. Unique among live edges by
/// (FromId, ToId, Kind, Origin, SourcePath), so a fact held by two cards keeps one edge per card file.
/// </summary>
[LogEntity("graph-edge")]
public sealed class GraphEdge : ILogged, IOrgScoped
{
    public long FromId { get; set; }
    public long ToId { get; set; }

    public string Kind { get; set; } = "";

    /// <summary>parser:&lt;name&gt; or agent.</summary>
    public string Origin { get; set; } = "";

    /// <summary>The file the edge was parsed from; null for an agent's link.</summary>
    public string? SourcePath { get; set; }

    /// <summary>0..1; parsers give 1 unless a match is heuristic.</summary>
    public double Confidence { get; set; } = 1;

    /// <summary>
    ///     The target's fingerprint when the edge was written: a different current one makes a citing fact stale (D95).
    /// </summary>
    public string? FingerprintSeen { get; set; }

    /// <summary>The 1-based source line, null when unknown; a moved line is no change of the edge (D166).</summary>
    public int? Line { get; set; }

    /// <summary>Canonical JSON of what the parser says beyond ends and kind (D165); null = none.</summary>
    public string? Attrs { get; set; }

    /// <summary>
    /// The organisation the slot was last written for; unlike OrgId never made stricter by the ends, so a moved slot
    /// is told from one naming another organisation's nodes. Null for an agent's link and old rows.
    /// </summary>
    public long? SlotOrgId { get; set; }

    public bool IsRemoved { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
}