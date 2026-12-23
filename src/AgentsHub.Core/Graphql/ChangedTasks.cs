namespace AgentsHub.Core.Graphql;

/// <param name="UntilSeq">The position the answer covers: the next afterSeq.</param>
/// <param name="Truncated">More than 200 tasks changed: refetch the screen.</param>
public sealed record ChangedTasks(IReadOnlyList<ChangedTask> Tasks, long UntilSeq, bool Truncated);
