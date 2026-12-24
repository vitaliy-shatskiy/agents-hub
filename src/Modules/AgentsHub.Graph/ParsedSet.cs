namespace AgentsHub.Graph;

/// <summary>A view's raw set.</summary>
/// <param name="Nodes">Edge ends and attributed nodes, by id, as the cut kept them.</param>
/// <param name="EdgesTotal">Every edge of the selection, counted before either cut.</param>
public sealed record ParsedSet(
    IReadOnlyList<SetNode> Nodes,
    IReadOnlyList<SetEdge> Edges,
    bool NodesCapped,
    bool EdgesCapped,
    int EdgesTotal)
{
    /// <summary>The attribute rows went over GraphService.MaxSetAttrChars: the nodes past it carry none here.</summary>
    public bool AttrsCapped { get; init; }
}
