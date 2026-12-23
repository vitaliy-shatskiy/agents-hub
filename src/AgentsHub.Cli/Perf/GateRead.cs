namespace AgentsHub.Cli.Perf;

/// <summary>The gate journal as read: rows per id and kind, malformed lines, rows of a kind a newer writer added.</summary>
public sealed record GateRead(IReadOnlyList<GateFlake> Flakes, int Malformed, int UnknownKinds);
