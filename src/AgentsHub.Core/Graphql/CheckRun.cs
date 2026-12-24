namespace AgentsHub.Core.Graphql;

/// <param name="Ran">
///     False: the check could not look (an unreadable path or repository, git failing); the fact is neither
///     stale nor verified.
/// </param>
public sealed record CheckRun(bool Holds, string Detail, FactNode Fact, bool Ran = true);
