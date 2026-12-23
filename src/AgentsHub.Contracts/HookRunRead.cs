namespace AgentsHub.Contracts;

/// <summary>What a hook journal read found: the runs, and how many lines were not a run (skipped, never fatal).</summary>
public sealed record HookRunRead(IReadOnlyList<HookRun> Runs, int Malformed);
