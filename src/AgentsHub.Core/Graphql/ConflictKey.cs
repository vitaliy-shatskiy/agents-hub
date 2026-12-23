namespace AgentsHub.Core.Graphql;

/// <summary>
///     The open conflicts of a fact asked for in a scope (<see cref="FactScope.Key" />); <paramref name="Sides" />: the
///     query asks a side of the conflict (its wording or fact), so <see cref="FactConflictLoader" /> reads the other
///     sides' rows with it.
/// </summary>
public readonly record struct ConflictKey(string Scope, long Id, bool Sides);
