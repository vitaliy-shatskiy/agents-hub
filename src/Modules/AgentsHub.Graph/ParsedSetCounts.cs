namespace AgentsHub.Graph;

public sealed record ParsedSetCounts(
    IReadOnlyDictionary<string, int> NodesByKind,
    IReadOnlyDictionary<string, int> EdgesByKind,
    bool NodesCapped,
    bool EdgesCapped,
    int EdgesTotal,
    IReadOnlyDictionary<SetField, int> Fields,
    IReadOnlyDictionary<EdgeEnds, int> EdgesByEnds);
