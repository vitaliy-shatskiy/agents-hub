namespace AgentsHub.Core.Graphql;

/// <summary>One container's live tasks (D171), counted per display status (statuses with tasks only, by status).</summary>
public sealed record AtlasContainerTasks(string Container, IReadOnlyList<AtlasTaskCount> Counts);
