using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A live link seen from the task: <see cref="Outgoing" /> = this task is its source. <see cref="Other" /> is null
///     when the other task's
///     organisation is outside the card's scope: its display id only.
/// </summary>
[GraphQLName("TaskLink")]
public sealed record SiteTaskLink(
    long LinkId,
    string Type,
    bool Outgoing,
    bool Readiness,
    string OtherDisplayId,
    TaskNode? Other);
