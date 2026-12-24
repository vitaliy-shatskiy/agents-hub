namespace AgentsHub.Install.Grants;

/// <summary>
///     What the grant planner is told: the hub's directories, the memory roots, the account (a placeholder before a first
///     install makes it) and the owner, and the optional sections. A null <see cref="AgentUsageSnapshot" /> or
///     <see cref="EcoFlagPath" /> is an absent section: nothing is planned, granted or defaulted for it.
/// </summary>
/// <param name="BinMadeByRun">
///     A first install: its publish makes <c>&lt;DataDir&gt;\bin</c> before the grants, so a missing bin is
///     the owner's grant made after the publish, never a block.
/// </param>
/// <param name="GitContainerSid">git's AppContainer SID, from the one helper that derives it from <see cref="RepoGrants.ContainerName" />.</param>
/// <param name="Names">How the plan's lines name the options and the flip grant: the running verb's words.</param>
public sealed record GrantOptions(
    string DataDir,
    string? BackupDir,
    string? QueueDir,
    string? HookJournalDir,
    IReadOnlyList<MemoryRoot> Roots,
    string AccountSid,
    IReadOnlyList<string> AccountGroups,
    string? OwnerSid,
    string? GitPath,
    string GitContainerSid,
    IOptionNames Names,
    string? AgentUsageSnapshot = null,
    string? AgentUsageTask = null,
    string? EcoFlagPath = null,
    bool BinMadeByRun = false)
{
    public string LogPath => Path.Combine(DataDir, InstallLog.FileName);

    /// <summary>The hub's own directories no optional section may lie in or above.</summary>
    public IReadOnlyList<string> HubDirs()
    {
        return [.. new[] { DataDir, BackupDir, QueueDir, HookJournalDir }.OfType<string>()];
    }

    public IReadOnlyList<string> AccountSids => AccessReading.HubAccountSids(AccountSid, AccountGroups);
}
