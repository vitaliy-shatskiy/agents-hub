namespace AgentsHub.Install.Publish;

/// <summary>The stage passed every <see cref="StageChecks" /> check.</summary>
public sealed record Published(string Stage) : PublishOutcome;
