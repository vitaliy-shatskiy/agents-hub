namespace AgentsHub.Cli.Tests;

public sealed record HookExeResult(int ExitCode, string Stdout, string Stderr, bool Killed, TimeSpan Lived);