using AgentsHub.Storage;

namespace AgentsHub.Graph.Domain;

/// <summary>
/// What one parser says about a node for one file (D165), replaced with its slot. Unique among live rows by
/// (NodeId, Origin, SourcePath). Work-class when its slot or its node is.
/// </summary>
[LogEntity("graph-node-attr")]
public sealed class GraphNodeAttr : ILogged, IOrgScoped
{
    public long NodeId { get; set; }

    public string Origin { get; set; } = "";

    /// <summary>
    ///     The slot's source: a path key, or a name such as git:&lt;repo&gt; for an attributes-only slot.
    /// </summary>
    public string SourcePath { get; set; } = "";

    /// <summary>The 1-based source line, when known.</summary>
    public int? Line { get; set; }

    /// <summary>A canonical JSON object, so an unchanged push writes nothing.</summary>
    public string Json { get; set; } = "{}";

    /// <summary>
    ///     The organisation the slot was last written for, never made stricter by the node; null for old rows.
    /// </summary>
    public long? SlotOrgId { get; set; }

    public bool IsRemoved { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
}