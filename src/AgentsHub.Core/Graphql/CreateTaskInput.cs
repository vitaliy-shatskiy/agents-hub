using AgentsHub.Ubt.Domain;
using HotChocolate;

namespace AgentsHub.Core.Graphql;

[GraphQLName("CreateTaskInput")]
public sealed class CreateTaskInput
{
    public required string Project { get; init; }
    public required string Title { get; init; }
    public string? Type { get; init; }
    public Priority? Priority { get; init; }
    public TaskSize? Size { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string>? Labels { get; init; }

    /// <summary>Required for P0 and P1 (the hub refuses such a task without it).</summary>
    public string? Acceptance { get; init; }
}
