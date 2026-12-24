namespace AgentsHub.Install.Plan;

/// <summary>A grant plan as the install plan prints it. Lines carry no step tag: the plan adds it where it places them.</summary>
/// <param name="Roots">Per configured memory root.</param>
/// <param name="RepositoryLines">The repository grants (git), printed after the git line of the preflight.</param>
/// <param name="AgentUsageReadable">The agent usage snapshot's directory is readable by the account today.</param>
/// <param name="RightsLines">Printed after the agent usage line.</param>
/// <param name="MemoryGrantLines">One line per memory-root and link entry, deny entries named.</param>
/// <param name="AnyGrant">True when a memory-root entry would be granted (else the plan says there is no grant to make).</param>
/// <param name="Blocked">The lines that block the run, in plan order.</param>
public sealed record GrantPlan(
    IReadOnlyList<RootReadState> Roots,
    IReadOnlyList<string> RepositoryLines,
    bool AgentUsageReadable,
    IReadOnlyList<string> RightsLines,
    IReadOnlyList<string> MemoryGrantLines,
    bool AnyGrant,
    IReadOnlyList<string> Blocked)
{
    public static readonly GrantPlan None = new([], [], false, [], [], false, []);
}
