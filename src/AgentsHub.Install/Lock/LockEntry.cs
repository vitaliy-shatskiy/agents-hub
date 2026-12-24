namespace AgentsHub.Install.Lock;

/// <summary>A try to take the install lock; <see cref="LockHeld" /> blocks the run.</summary>
public abstract record LockEntry
{
    private protected LockEntry()
    {
    }
}