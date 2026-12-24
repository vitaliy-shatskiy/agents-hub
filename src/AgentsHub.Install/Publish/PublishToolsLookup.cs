namespace AgentsHub.Install.Publish;

/// <summary>Exactly one of the two is set.</summary>
public sealed record PublishToolsLookup(PublishTools? Tools, string? Missing)
{
    /// <summary>A package is copied: no tool is looked for.</summary>
    public static PublishToolsLookup NotNeeded { get; } = new(null, "a package is not built");
}
