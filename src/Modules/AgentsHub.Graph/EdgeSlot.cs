namespace AgentsHub.Graph;

/// <summary>What one origin holds for one source file; a null Attrs leaves attribute rows alone.</summary>
public sealed record EdgeSlot(
    long OrgId,
    string Origin,
    string SourcePath,
    IReadOnlyList<EdgeDraft> Edges,
    IReadOnlyList<NodeDraft>? Nodes = null,
    IReadOnlyList<NodeAttrDraft>? Attrs = null);