namespace AgentsHub.Install.Plan;

/// <summary>What planning a run came to, with every line it prints in order.</summary>
public abstract record PlanOutcome
{
    private protected PlanOutcome(IReadOnlyList<string> lines)
    {
        Lines = lines;
    }

    public IReadOnlyList<string> Lines { get; }

    public abstract int Exit { get; }
}