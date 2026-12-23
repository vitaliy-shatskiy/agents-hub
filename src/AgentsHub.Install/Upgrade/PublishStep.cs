namespace AgentsHub.Install.Upgrade;

/// <summary>A null Next means nothing was replaced.</summary>
public sealed record PublishStep(HubRegistration? Next, IReadOnlyList<string> Lines, string? Failure = null);
