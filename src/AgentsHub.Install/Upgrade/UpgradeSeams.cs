using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Upgrade;

/// <summary>What the upgrade needs besides the port and the plan.</summary>
public sealed record UpgradeSeams(IUpgradeSteps Steps, IUpgradeDatabase Data, IPlanReads Reads, CommandNames Commands);
