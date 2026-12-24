namespace AgentsHub.Install.Plan;

/// <summary>What the plan reads besides the machine port.</summary>
public sealed record PlanSeams(IGrantPlanner Grants, IRetentionPreview Retention, IPlanReads Reads);
