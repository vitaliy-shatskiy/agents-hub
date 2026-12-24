namespace AgentsHub.Install.Plan;

/// <summary>The plan holds; under a dry run the lines are the whole output.</summary>
public sealed record Planned(IReadOnlyList<string> Lines, InstallPlan Plan) : PlanOutcome(Lines)
{
    public override int Exit => 0;
}