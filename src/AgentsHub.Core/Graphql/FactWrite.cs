namespace AgentsHub.Core.Graphql;

/// <param name="Superseded">The old fact when the write made a new one.</param>
public sealed record FactWrite(FactNode Fact, FactNode? Superseded);
