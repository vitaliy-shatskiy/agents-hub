namespace AgentsHub.Install.Settings;

/// <summary>One configured memory root; Org is <c>Personal</c> or a work org.</summary>
public sealed record MemoryRootSetting(int Index, string? Path, string? Org, string? RepoPath)
{
    /// <summary>How the plan names it.</summary>
    public string Kind => string.Equals(Org, "personal", StringComparison.OrdinalIgnoreCase) ? "personal" : $"work ({Org})";
}
