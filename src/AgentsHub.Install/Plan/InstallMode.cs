namespace AgentsHub.Install.Plan;

/// <summary>What a run does, decided by the preflight; RepairOnly and OpenOnly finish a swap an earlier run left.</summary>
public enum InstallMode
{
    FirstInstall,
    Upgrade,
    SwitchesOnly,
    RepairOnly,
    OpenOnly,
}
