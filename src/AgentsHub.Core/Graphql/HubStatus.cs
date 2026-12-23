namespace AgentsHub.Core.Graphql;

/// <param name="LastSeq">The change log's newest Seq (0 when empty): the shell subscribes to the changes after it.</param>
public sealed record HubStatus(
    string Version,
    BackupState Backup,
    QueueState Queue,
    IReadOnlyList<WorkerState> Workers,
    EcoInfo? Eco,
    long LastSeq);
