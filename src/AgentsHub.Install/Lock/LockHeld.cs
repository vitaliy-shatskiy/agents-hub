namespace AgentsHub.Install.Lock;

/// <summary>Another run holds the lock, or it could not be taken.</summary>
public sealed record LockHeld(string Reason) : LockEntry;