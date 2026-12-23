namespace AgentsHub.Core.Graphql;

/// <summary>The limits the client reads instead of repeating them.</summary>
/// <param name="Bulk">The most tasks one bulk write takes.</param>
public sealed record TaskLimits(int Bulk);
