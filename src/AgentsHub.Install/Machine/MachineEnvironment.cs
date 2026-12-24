namespace AgentsHub.Install.Machine;

/// <summary>Where Windows keeps the machine's environment variables.</summary>
public static class MachineEnvironment
{
    /// <summary>Below HKEY_LOCAL_MACHINE.</summary>
    public const string Key = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
}
