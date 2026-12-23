using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>A conflicting change the owner confirmed (its entity, id and field as the preview named them).</summary>
[GraphQLName("UndoFieldInput")]
public sealed class SiteUndoFieldInput
{
    public required string Entity { get; init; }
    public long EntityId { get; init; }
    public required string Field { get; init; }
}
