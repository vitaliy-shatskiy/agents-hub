using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>What an apply did: the tasks as they are now, the change lines reverted and kept.</summary>
[GraphQLName("UndoResult")]
public sealed record SiteUndoResult(IReadOnlyList<TaskNode> Tasks, int Reverted, int Kept);
