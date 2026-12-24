namespace AgentsHub.Core.Graphql;

/// <param name="Waiting">Writes in the hub's offline queue directory not replayed yet.</param>
/// <param name="Rejected">Queued writes the replay set aside.</param>
public sealed record QueueState(int Waiting, int Rejected);
