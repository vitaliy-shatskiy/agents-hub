namespace AgentsHub.Install.Machine;

/// <summary>HiveLoaded: left in place, because Windows keeps the registry hive of an account that ran a service loaded until it restarts.</summary>
public enum ProfileRemoval
{
    Removed,
    NotFound,
    HiveLoaded,
}
