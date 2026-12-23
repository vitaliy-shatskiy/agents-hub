namespace AgentsHub.Install.Publish;

/// <summary>The stage the publish made is removed, nothing else was touched.</summary>
public sealed record PublishRefused(string Reason) : PublishOutcome;
