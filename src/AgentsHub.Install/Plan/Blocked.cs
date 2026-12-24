namespace AgentsHub.Install.Plan;

/// <summary>At least one <c>blocked:</c> line; nothing changed.</summary>
public sealed record Blocked(IReadOnlyList<string> Lines) : PlanOutcome(Lines)
{
    public override int Exit => 2;
}