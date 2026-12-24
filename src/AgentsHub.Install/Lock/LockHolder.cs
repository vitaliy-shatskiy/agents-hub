namespace AgentsHub.Install.Lock;

/// <summary>Started is the recorded start as printed, or <c>unreadable</c>.</summary>
public sealed record LockHolder(int ProcessId, string Started, bool Alive);
