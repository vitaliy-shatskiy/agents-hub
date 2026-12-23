namespace AgentsHub.Install.Plan;

/// <summary>Everything a plan is made from besides the machine.</summary>
public sealed record PlanInputs(
    InstallOptions Options,
    InstallDefaults Defaults,
    SourceFacts Source,
    string OwnerSid,
    CommandNames Commands);
