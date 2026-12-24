namespace AgentsHub.Install.Grants;

/// <summary>A null target cannot be resolved; a capped search ends with one row whose <see cref="Capped" /> is true.</summary>
internal sealed record LinkFound(string Link, string? Target, bool Capped);
