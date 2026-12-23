using AgentsHub.Install.Package;

namespace AgentsHub.Install.Plan;

/// <summary>
///     One run's options with every default applied: full paths, switch names checked, an empty string for an optional value
///     not configured.
/// </summary>
public sealed record ResolvedOptions
{
    public required InstallOptions Given { get; init; }

    public required string Account { get; init; }

    public required string DataDir { get; init; }

    public required string QueueDir { get; init; }

    public required string HookJournalDir { get; init; }

    public required string BackupDir { get; init; }

    public required string Version { get; init; }

    /// <summary>The checkout to build, or the package's directory.</summary>
    public required string Repo { get; init; }

    /// <summary>Copied instead of a build; null: <see cref="Repo" /> is a checkout.</summary>
    public PackageSource? Package { get; init; }

    public required string EcoFlagPath { get; init; }

    public required string AgentUsageSnapshot { get; init; }

    public required string AgentUsageTask { get; init; }

    public required string GitPath { get; init; }

    public required IReadOnlyList<string> Enable { get; init; }

    public required IReadOnlyList<string> Disable { get; init; }

    /// <summary>The installing user, the hub's owner.</summary>
    public required string OwnerSid { get; init; }

    /// <summary>A switches-only run: no build, the installed image restarted on new settings.</summary>
    public bool SwitchesOnly => Enable.Count + Disable.Count > 0;

    public string BinRoot => Path.Join(DataDir, "bin");

    public string InstallLog => Path.Join(DataDir, "install-log.json");

    public bool BackupInData => BackupDir.StartsWith(DataDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}
