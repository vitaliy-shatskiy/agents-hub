namespace AgentsHub.Hooks;

/// <summary>A child process run to its end: its exit code and what it wrote to stdout.</summary>
public sealed record ProcessRun(int ExitCode, string Stdout);
