namespace AgentsHub.Cli;

/// <summary>A bad argument found after parsing (a missing file, two exclusive options); exits 2 with its message.</summary>
public sealed class UsageException(string message) : Exception(message);
