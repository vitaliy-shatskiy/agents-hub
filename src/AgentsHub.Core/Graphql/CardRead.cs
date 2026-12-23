namespace AgentsHub.Core.Graphql;

/// <param name="Changed">The pass took something in (an update, an insert or a retirement).</param>
public sealed record CardRead(CardFile File, bool Changed);
