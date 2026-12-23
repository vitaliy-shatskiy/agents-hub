using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>Fields to change; a field left out stays; <see cref="Clear" /> empties the named ones.</summary>
[GraphQLName("TaskPatchInput")]
public sealed class TaskPatchInput
{
    public string? Title { get; init; }
    public string? Type { get; init; }
    public Priority? Priority { get; init; }
    public TaskSize? Size { get; init; }
    public double? Hours { get; init; }
    public string? Description { get; init; }
    public string? Design { get; init; }
    public string? Acceptance { get; init; }
    public DateTimeOffset? DeferUntil { get; init; }
    public DateTimeOffset? DueAt { get; init; }
    public IReadOnlyList<TaskField>? Clear { get; init; }

    internal TaskPatch ToPatch()
    {
        return new TaskPatch(Title, Type, Priority, Size, Hours is { } h ? Math.Round((decimal)h, 2) : null,
            Description, Design,
            Acceptance,
            DeferUntil, DueAt, Clear);
    }
}
