namespace AgentsHub.Install.Plan;

/// <summary>The grants the plan prints and the preflight blocks on. Reads the machine only; the apply step makes the grants.</summary>
public interface IGrantPlanner
{
    /// <summary>One line when an option naming a grant target is refused before anything else is read; null when none is.</summary>
    string? Refusal(ResolvedOptions options, CommandNames commands);

    /// <summary>Before a first install makes the account, the request holds a placeholder SID.</summary>
    GrantPlan Plan(GrantPlanRequest request);
}
