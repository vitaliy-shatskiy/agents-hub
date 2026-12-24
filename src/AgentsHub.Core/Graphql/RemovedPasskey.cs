namespace AgentsHub.Core.Graphql;

/// <param name="ThisSession">This browser signed in with it: the session stays signed in.</param>
public sealed record RemovedPasskey(string? Name, string Hostname, bool ThisSession);
