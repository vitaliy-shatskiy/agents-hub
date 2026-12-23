using AgentsHub.Ubt;
using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>One owner site write: the tasks it touches at their revision now (sent back on apply) and its change lines.</summary>
[GraphQLName("UndoStep")]
public sealed record SiteUndoStep(
    long WriteId,
    DateTimeOffset At,
    IReadOnlyList<SiteUndoTask> Tasks,
    IReadOnlyList<UndoChange> Changes);
