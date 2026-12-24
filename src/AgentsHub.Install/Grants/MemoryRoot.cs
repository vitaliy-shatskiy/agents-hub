namespace AgentsHub.Install.Grants;

/// <summary>One configured <c>Memory__Roots__&lt;i&gt;</c> entry.</summary>
public sealed record MemoryRoot(int Index, string? Path, string? Org, string? RepoPath);
