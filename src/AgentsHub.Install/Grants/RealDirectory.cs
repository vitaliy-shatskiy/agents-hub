namespace AgentsHub.Install.Grants;

/// <summary>A path with every link on the way replaced by where it ends.</summary>
/// <param name="Real">The path links resolved; null when a link's target cannot be resolved.</param>
/// <param name="Link">The first link on the way; null when there is none.</param>
public sealed record RealDirectory(string? Real, string? Link);
