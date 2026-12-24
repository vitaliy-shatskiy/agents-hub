namespace AgentsHub.Install.Grants;

/// <summary>
///     Every grant a run plans, read-only: the sections, the logged rows the apply removes first, the printed lines and the
///     blocked lines. A plan with a blocked line is never applied.
/// </summary>
/// <param name="Lines">The preflight's lines in the order the upgrade dry run prints them (memory roots, git, agent usage, hook journal, eco, owner bin).</param>
/// <param name="RootLines">The memory roots' grant lines (step 4), printed after the binaries' plan.</param>
/// <param name="Blocked">One line per refusal, without the <c>blocked: </c> prefix; any = exit 2, nothing changed.</param>
public sealed record GrantPlan(
    IReadOnlyList<PlannedGrant> MemoryRoots,
    IReadOnlyList<PlannedGrant> Repositories,
    PlannedGrant? AgentUsage,
    EcoFolderPlan? Eco,
    PlannedGrant? OwnerBin,
    IReadOnlyList<GrantRow> StaleAgentUsage,
    IReadOnlyList<GrantRow> StaleRepositories,
    IReadOnlyList<PlanLine> Lines,
    IReadOnlyList<PlanLine> RootLines,
    IReadOnlyList<string> Blocked)
{
    public bool IsBlocked => Blocked.Count > 0;
}
