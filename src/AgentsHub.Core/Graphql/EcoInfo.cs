namespace AgentsHub.Core.Graphql;

/// <param name="Since">When the eco mode began, from the flag's <c>since</c>; null when the flag has none.</param>
/// <param name="Until">When the eco mode ends; null = until the flag changes.</param>
public sealed record EcoInfo(DateTimeOffset? Since, DateTimeOffset? Until);
