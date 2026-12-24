namespace AgentsHub.Install.Machine;

/// <summary><see cref="TimedOut" />: the tree was killed at the timeout.</summary>
public sealed record ProcessResult(int ExitCode, string Output, string Error, bool TimedOut);
