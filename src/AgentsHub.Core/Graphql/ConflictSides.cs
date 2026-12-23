using AgentsHub.Memory;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The rows of a conflict's two facts as the scope sees them (<see cref="FactRowLoader.RowsAsync" />, architecture 8.1): null for
///     a side the conflict does not name or a fact the scope does not see.
/// </summary>
public sealed record ConflictSides(FactRow? Hub, FactRow? File);
