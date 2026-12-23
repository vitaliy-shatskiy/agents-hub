using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Plan;

/// <summary>One planning run's shared state.</summary>
internal sealed record PlanRun(
    PlanInputs Inputs,
    ResolvedOptions Options,
    IReadOnlyList<string> Existing,
    IReadOnlyList<string> NewSettings,
    InstallMachine Machine,
    PlanSeams Seams,
    PlanText Text);
