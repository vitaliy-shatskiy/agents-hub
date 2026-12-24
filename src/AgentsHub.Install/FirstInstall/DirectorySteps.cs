using AgentsHub.Install.Grants;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     The hub's directories. A directory that exists as a link is refused; a data or backup directory that exists
///     before the first install is trusted only when Administrators or SYSTEM own it.
/// </summary>
internal static class DirectorySteps
{
    public static FirstInstallStep Data { get; } = new("data directory",
        run => [.. DirectoryClose.DataDirs(run.Options).Select(run.Directory), .. FoundTree(run, run.Options.DataDir)],
        (run, _) => Task.FromResult(DirectoryClose.CloseData(run.Machine, run.Options, run.AccountSid)));

    public static FirstInstallStep Backup { get; } = new("backup directory",
        run => run.Options.BackupInData ? [] : [run.Directory(run.Options.BackupDir), .. FoundTree(run, run.Options.BackupDir)],
        (run, _) => Task.FromResult(run.Options.BackupInData ? null : CloseBackup(run)));

    public static FirstInstallStep Queue { get; } = new("queue directory access",
        run => [run.Directory(run.Options.QueueDir), run.Entries(run.Options.QueueDir)],
        (run, _) => Task.FromResult(GrantQueue(run)));

    public static FirstInstallStep HookJournal { get; } = new("hook journal directory access",
        run => [run.Directory(run.Options.HookJournalDir), run.Entries(run.Options.HookJournalDir)],
        (run, _) => Task.FromResult(HookJournalGrant.Apply(run.Guard, run.Options.HookJournalDir, run.AccountSid).Failure));

    /// <summary>Records a found directory's tree before its close rewrites owners and lists; nothing for one the run makes.</summary>
    private static IReadOnlyList<JournalObject> FoundTree(FirstInstallRun run, string dir)
    {
        return run.Found(dir) ? FoundSecurity.Record(run.Machine, run.Journal, dir) : [];
    }

    private static string? CloseBackup(FirstInstallRun run)
    {
        var backup = run.Options.BackupDir;
        var machine = run.Machine;
        if (DirectoryClose.Refusal(machine, backup, "backup directory ") is { } refused)
            return refused;
        DirectoryClose.Make(machine, backup);
        if (DirectoryClose.IsLink(machine, backup))
            return $"backup directory {backup} is a link";
        DirectoryClose.CloseProtected(machine, run.AccountSid, backup, WellKnown.FullMask);
        DirectoryClose.OwnedByAdministrators(machine, backup);
        return null;
    }

    private static string? GrantQueue(FirstInstallRun run)
    {
        var queue = run.Options.QueueDir;
        DirectoryClose.Make(run.Machine, queue);
        if (DirectoryClose.IsLink(run.Machine, queue))
            return $"queue directory {queue} is a link; refusing to grant the hub account access through it";
        run.Machine.AccessControl.GrantReplacing(queue, GrantSpec.TreeModify.EntryFor(run.AccountSid));
        return null;
    }
}
