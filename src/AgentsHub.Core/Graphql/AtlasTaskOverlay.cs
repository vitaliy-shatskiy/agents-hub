namespace AgentsHub.Core.Graphql;

/// <summary>
///     The live Tasks overlay (D171): per container its tasks by status; <c>total</c> counts a task once, however many
///     containers it
///     touches.
/// </summary>
public sealed record AtlasTaskOverlay(IReadOnlyList<AtlasContainerTasks> Containers, int Total, DateTimeOffset ReadAt);
