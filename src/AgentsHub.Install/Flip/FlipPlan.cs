using AgentsHub.Install.Grants;

namespace AgentsHub.Install.Flip;

/// <summary>Links are the directory links inside the directory, which the Modify grant does not reach.</summary>
public sealed record FlipPlan(PlannedGrant Grant, IReadOnlyList<string> Links);
