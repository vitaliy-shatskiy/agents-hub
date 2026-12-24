namespace AgentsHub.Core.Graphql;

/// <param name="NotWritten">
///     The card files the generator left: the conflict's own card as <c>path: reason</c>, any other
///     only counted (the write names no scope, architecture 8.1, V3).
/// </param>
public sealed record ConflictResolution(FactNode? Fact, IReadOnlyList<string> NotWritten);
