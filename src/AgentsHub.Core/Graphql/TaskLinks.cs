namespace AgentsHub.Core.Graphql;

public sealed record TaskLinks(IReadOnlyList<SiteTaskLink> Items, int TotalCount);
