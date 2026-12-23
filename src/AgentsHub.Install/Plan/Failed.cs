namespace AgentsHub.Install.Plan;

/// <summary>A step could not go on; nothing changed.</summary>
public sealed record Failed(IReadOnlyList<string> Lines) : PlanOutcome(Lines)
{
    public override int Exit => 1;
}