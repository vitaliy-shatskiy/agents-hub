namespace AgentsHub.Install.Plan;

/// <summary>
///     Every option of the install verbs as given. Null was not passed (the registered value or the default applies); an
///     empty string was passed empty and removes the optional section.
/// </summary>
public sealed record InstallOptions
{
    public string Account { get; init; } = "aghub";

    public string? DataDir { get; init; }

    public string? QueueDir { get; init; }

    public string? HookJournalDir { get; init; }

    public string? BackupDir { get; init; }

    public string? Version { get; init; }

    /// <summary>The checkout to build; null: the package around the running aghub, else the checkout above it or the current directory.</summary>
    public string? Repo { get; init; }

    public string? ConfigFile { get; init; }

    /// <summary>A first install leaves the machine Path as it is.</summary>
    public bool NoPath { get; init; }

    /// <summary>A comma list in one item is split.</summary>
    public IReadOnlyList<string> Enable { get; init; } = [];

    public IReadOnlyList<string> Disable { get; init; } = [];

    public bool RecloseDataDir { get; init; }

    public bool AllowSchemaChange { get; init; }

    public string? EcoFlagPath { get; init; }

    public string? AgentUsageSnapshot { get; init; }

    public string? AgentUsageTask { get; init; }

    public string? GitPath { get; init; }

    public string? FlipGrant { get; init; }

    public string? FlipRevoke { get; init; }

    public string? RestoreAccess { get; init; }

    /// <summary>Versions kept besides current; null: the verb's default.</summary>
    public int? Retain { get; init; }

    public bool KeepFlipGrants { get; init; }

    public bool RemoveAccount { get; init; }

    public bool RemoveData { get; init; }

    public bool WipeData { get; init; }

    /// <summary>The confirmation <see cref="WipeData" /> requires.</summary>
    public bool ConfirmWipeData { get; init; }

    public bool NoBackup { get; init; }

    /// <summary>The CLI the restart uses for its backup (full path); null: the one beside the service.</summary>
    public string? Aghub { get; init; }

    /// <summary>False: a dry run that prints the plan and changes nothing.</summary>
    public bool Apply { get; init; }
}
