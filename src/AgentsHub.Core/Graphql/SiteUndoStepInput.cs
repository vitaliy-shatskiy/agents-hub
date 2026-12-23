using HotChocolate;

namespace AgentsHub.Core.Graphql;

[GraphQLName("UndoStepInput")]
public sealed class SiteUndoStepInput
{
    public long WriteId { get; init; }
    public required IReadOnlyList<TaskAtInput> Tasks { get; init; }
    public IReadOnlyList<SiteUndoFieldInput>? Confirmed { get; init; }
}
