using HotChocolate;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>A task and the revision the client saw (a bulk write).</summary>
[GraphQLName("TaskAtInput")]
public sealed class TaskAtInput
{
    [ID("Task")] public long Id { get; init; }

    public long Revision { get; init; }
}
