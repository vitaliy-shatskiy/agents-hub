namespace AgentsHub.Install.Publish;

/// <summary>Exactly one of the two is set.</summary>
public sealed record PublishToolsLookup(PublishTools? Tools, string? Missing);
