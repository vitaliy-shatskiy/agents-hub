namespace AgentsHub.Core.Graphql;

/// <param name="Matches">The task matches the screen's filter now; a row that stopped matching stays, dimmed.</param>
public sealed record ChangedTask(TaskNode Task, bool Matches);
