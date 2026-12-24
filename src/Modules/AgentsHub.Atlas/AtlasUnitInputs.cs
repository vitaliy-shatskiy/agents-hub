using AgentsHub.Graph;

namespace AgentsHub.Atlas;

/// <summary>
///     What a view's units are counted from: the same numbers from a whole set and from the store's counting read.
/// </summary>
public sealed record AtlasUnitInputs(
    IReadOnlyDictionary<string, int> NodesByKind,
    IReadOnlyDictionary<string, int> EdgesByKind,
    IReadOnlyDictionary<SetField, int> Fields,
    IReadOnlyDictionary<EdgeEnds, int> EdgesByEnds);
