namespace AgentsHub.Cli.Perf;

/// <summary>One id of the landing gate's journal (a test or <c>step:&lt;name&gt;</c>) and one kind, aggregated.</summary>
public sealed record GateFlake(
    string Name,
    string Kind,
    int Count,
    double? MaxSeconds,
    DateTimeOffset? Last,
    string? Log);
