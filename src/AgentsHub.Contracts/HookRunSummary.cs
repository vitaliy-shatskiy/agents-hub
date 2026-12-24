namespace AgentsHub.Contracts;

/// <summary>One verb at one load bucket (<c>low</c>, <c>high</c>, <c>unknown</c>): runs, p50 and p95 wall ms, misses.</summary>
public sealed record HookRunSummary(string Verb, string Load, int Count, double P50, double P95, int Misses);
