namespace AgentsHub.Core.Graphql;

/// <param name="LeftCards">The cards the fact left (real paths), those the caller's scope sees (architecture 8.1, V3).</param>
public sealed record RetiredFact(FactNode Fact, IReadOnlyList<string> LeftCards);
