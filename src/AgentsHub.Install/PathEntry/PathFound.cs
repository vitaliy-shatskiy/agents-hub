namespace AgentsHub.Install.PathEntry;

/// <summary>Whether the machine Path holds an entry.</summary>
/// <param name="Problem">Why that is not known; null when it is.</param>
public sealed record PathFound(bool Held, string? Problem);
