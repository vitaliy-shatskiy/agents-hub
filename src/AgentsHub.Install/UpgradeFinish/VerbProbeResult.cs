namespace AgentsHub.Install.UpgradeFinish;

/// <summary>The preflight verb probe's verdict.</summary>
/// <param name="Problem">Why the installed build cannot run the preflight; null when it can.</param>
/// <param name="Warning">The probe's directory could not be deleted; never changes the verdict.</param>
public sealed record VerbProbeResult(string? Problem, string? Warning);
