using AgentsHub.Ubt;
using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <param name="Since">When needs-owner was last added; <see cref="AskedBy" /> is that write.</param>
/// <param name="Question">The first paragraph of the description, else the newest note.</param>
/// <param name="ContextNote">The newest note when it is not the question.</param>
[GraphQLName("WaitingItem")]
public sealed record SiteWaitingItem(
    TaskNode Task,
    DateTimeOffset Since,
    Provenance AskedBy,
    string? Question,
    string? ContextNote);
