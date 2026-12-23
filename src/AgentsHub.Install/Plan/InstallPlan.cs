namespace AgentsHub.Install.Plan;

/// <summary>What the apply steps take from a plan that holds.</summary>
/// <param name="PreflightLines">How many leading lines the preflight printed: an apply run prints those, not the dry-run steps.</param>
public sealed record InstallPlan(
    ResolvedOptions Options,
    InstallMode Mode,
    IReadOnlyList<string> ExistingSettings,
    IReadOnlyList<string> NewSettings,
    GrantPlan Grants,
    int PreflightLines);
