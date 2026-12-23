using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A link as it was; the other task's title and status as they were then, null when its organisation is outside
///     the card's scope.
/// </summary>
[GraphQLName("TaskLinkVersion")]
public sealed record SiteTaskLinkVersion(
    long LinkId,
    string Type,
    bool Outgoing,
    bool Readiness,
    string OtherDisplayId,
    string? OtherTitle,
    SiteTaskStatus? OtherStatus);
