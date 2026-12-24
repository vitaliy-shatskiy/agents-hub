namespace AgentsHub.Graph;

/// <summary>A session-summary node and its attribute row; Json is null when the caller holds this revision.</summary>
public sealed record SessionText(
    NodeRef Ref,
    string Label,
    long OrgId,
    string? Json,
    long AttrId = 0,
    long Revision = 0,
    IReadOnlyList<SessionReference>? References = null);
