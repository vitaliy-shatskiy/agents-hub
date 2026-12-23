using AgentsHub.Graph;

namespace AgentsHub.Atlas;

/// <summary>
/// One parser's edges of one file. Keep: the file could not be read, so what the hub holds stays.
/// Attrs: the slot's attribute rows become exactly these (D165).
/// </summary>
public sealed record AtlasSlot(
    long OrgId,
    string Origin,
    string SourcePath,
    IReadOnlyList<EdgeDraft> Edges,
    IReadOnlyList<NodeDraft> Nodes,
    bool Keep = false,
    IReadOnlyList<NodeAttrDraft>? Attrs = null);
