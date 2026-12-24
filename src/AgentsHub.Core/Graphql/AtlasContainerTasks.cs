namespace AgentsHub.Core.Graphql;

/// <summary>One container's live tasks, counted per display status (statuses with tasks only, by status).</summary>
public sealed record AtlasContainerTasks(string Container, IReadOnlyList<AtlasTaskCount> Counts);
