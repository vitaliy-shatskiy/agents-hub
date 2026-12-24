namespace AgentsHub.Install.Machine;

/// <summary>The registry <c>Start</c> value of a service.</summary>
public enum ServiceStartMode
{
    Boot = 0,
    System = 1,
    Automatic = 2,
    Manual = 3,
    Disabled = 4,
}
