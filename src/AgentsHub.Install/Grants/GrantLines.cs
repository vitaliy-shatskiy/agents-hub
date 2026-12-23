namespace AgentsHub.Install.Grants;

/// <summary>The printed lines of the grant plans, pinned by the dry-run golden files, the options in the running verb's words.</summary>
public static class GrantLines
{
    /// <summary>The lines of one memory root's entry: the action, then each deny entry left alone.</summary>
    public static IReadOnlyList<string> MemoryRoot(PlannedGrant entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var head = entry.Action switch
        {
            GrantAction.Grant => $"grant read: {entry.Line}   # {entry.Why}",
            GrantAction.Present => $"nothing to grant on {entry.Path}: {entry.Reason}   # {entry.Why}",
            GrantAction.Covered => $"no grant of its own on {entry.Path}: {entry.Reason}   # {entry.Why}",
            _ => $"NO grant on {entry.Path}: {entry.Reason}   # {entry.Why}",
        };
        return [head, .. entry.Deny.Select(d => $"  {entry.Path} has a deny entry, left alone: {d}")];
    }

    /// <summary>The closing lines of the memory roots' plan.</summary>
    public static IReadOnlyList<string> MemoryRootsTail(IReadOnlyList<PlannedGrant> plan, string logPath, IOptionNames names)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(names);
        List<string> lines = [];
        if (!plan.Any(e => e.Action == GrantAction.Grant))
            lines.Add("no grant to make");
        lines.Add(
            $"each grant is logged in {logPath} before it is applied and read back after; no write right is granted (Modify on a flipped memory directory is {names.FlipGrant}'s, a run of its own)");
        return lines;
    }

    public static string AgentUsage(PlannedGrant? plan, IOptionNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return plan is null
            ? $"agent usage: no snapshot configured ({names.Flag("AgentUsageSnapshot")}): no grant; the site does not show the Agents page"
            : "agent usage: " + plan.Action switch
            {
                GrantAction.Grant => $"grant read: {plan.Line}   # {plan.Why}; logged like the others",
                GrantAction.Present => $"nothing to grant on {plan.Path}: {plan.Reason}   # {plan.Why}",
                _ => $"NO grant on {plan.Path}: {plan.Reason}   # {plan.Why}",
            };
    }

    public static string Eco(EcoFolderPlan? plan, IOptionNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (plan is null)
            return $"eco flag: not configured ({names.Flag("EcoFlagPath")}): no folder, no grant; the status bar shows no eco signal";
        var what = plan.Action switch
        {
            EcoFolderAction.Create => "created, closed to the owner's user (Modify), SYSTEM and Administrators (Full), then read for the hub account",
            EcoFolderAction.Close => $"closed ({plan.Reason}), then read for the hub account",
            EcoFolderAction.Grant => "read for the hub account (the folder is closed already)",
            EcoFolderAction.Present => "as it should be: nothing to do",
            _ => $"NO grant: {plan.Reason}",
        };
        return $"eco flag {plan.Flag} (Site__EcoFlagPath): folder {plan.Path} {what}; the read grant is logged like the others";
    }

    public static string OwnerBin(PlannedGrant plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Action switch
        {
            GrantAction.Grant => $"grant read and execute to the owner's user: {plan.Line}   # {plan.Why}; logged like the others, nothing else of the hub's opened to him",
            GrantAction.Present => $"nothing to grant on {plan.Path}: {plan.Reason}   # {plan.Why}",
            _ => $"NO grant on {plan.Path} for the owner's user: {plan.Reason}",
        };
    }

    /// <summary>The first install's line for the owner's grant on the bin its publish makes.</summary>
    public static string OwnerBinAfterPublish(PlannedGrant plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Action == GrantAction.Grant
            ? $@"grant read and execute to the owner's user: {plan.Line}   # D183: aghub runs non-elevated; never on {Path.GetDirectoryName(plan.Path)} itself, data\, secrets\ or the backups; logged like the others"
            : OwnerBin(plan);
    }

    public static string Repository(PlannedGrant entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Action switch
        {
            GrantAction.Grant => $"repository: grant {entry.Holder}: {entry.Line}   # {entry.Why}; logged (purpose {RepoGrants.Purpose})",
            GrantAction.Present => $"repository: nothing to grant on {entry.Path}: {entry.Reason}   # {entry.Why}",
            _ => $"repository: NO grant on {entry.Path} for {entry.Holder}: {entry.Reason}",
        };
    }

    public static string HookJournal(string dir, string sid)
    {
        return $"hook journal: grant read: {HookJournalGrant.Line(dir, sid)}   # the weekly hook-perf job reads the hooks' journal; read and execute only, never a write right, never through a link; made when the directory is new or missing";
    }
}
