using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     Closes the hub's directories. <see cref="CloseData(InstallMachine, ResolvedOptions, string)" /> is the one close of
///     <c>&lt;DataDir&gt;</c>, shared by the first install and the upgrade's <c>--reclose-data-dir</c>.
/// </summary>
internal static class DirectoryClose
{
    /// <summary>
    ///     The data directory closed with data\, secrets\, bin\ (and a backup directory inside it): null when done, else why
    ///     not. Its reset wipes every owner and entry below it.
    /// </summary>
    public static string? CloseData(InstallMachine machine, ResolvedOptions options, string accountSid)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(options);
        var dataDir = options.DataDir;
        if (Refusal(machine, dataDir, "") is { } refused)
            return refused;
        Make(machine, dataDir);
        // close first: until inheritance is cut, the parent lets any user create files here and keep owning them
        CloseProtected(machine, accountSid, dataDir, GrantSpec.ReadExecuteMask);
        foreach (var dir in DataDirs(options).Skip(1))
            Make(machine, dir);
        if (options.BackupInData && IsLink(machine, options.BackupDir))
            return $"backup directory {options.BackupDir} is a link";
        OwnedByAdministrators(machine, dataDir);
        foreach (var dir in OwnedInData(options))
            machine.AccessControl.GrantReplacing(dir, WellKnown.Tree(accountSid, WellKnown.FullMask));
        return null;
    }

    public static string? RecloseData(InstallMachine machine, ResolvedOptions options)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(options);
        return machine.Accounts.Find(options.Account) is { } account
            ? CloseData(machine, options, account.Sid)
            : $"the account {options.Account} is not found: {options.DataDir} is not closed";
    }

    /// <summary>The data directory and the directories made in it, outermost first.</summary>
    public static List<string> DataDirs(ResolvedOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return [o.DataDir, .. OwnedInData(o), Path.Join(o.DataDir, "bin")];
    }

    /// <summary>A link refused; an existing directory the journal did not make must be owned by Administrators or SYSTEM.</summary>
    public static string? Refusal(InstallMachine machine, string dir, string what)
    {
        ArgumentNullException.ThrowIfNull(machine);
        if (machine.Files.Stat(dir) is null)
            return null;
        if (IsLink(machine, dir))
            return $"{what}{dir} is a link";
        var owner = machine.AccessControl.Read(dir)?.Owner ?? "nobody readable";
        return owner is WellKnownSids.Administrators or WellKnownSids.LocalSystem
            ? null
            : $"{what}{dir} exists and is owned by {owner}, not by Administrators or SYSTEM: inspect it, remove it, then run again";
    }

    /// <summary>
    ///     <c>icacls &lt;dir&gt; /inheritance:r /grant:r SYSTEM:F Administrators:F account:&lt;right&gt;</c>: inherited entries
    ///     dropped, the three SIDs' own entries replaced, every other own entry kept in its order.
    /// </summary>
    public static void CloseProtected(InstallMachine machine, string accountSid, string dir, int accountMask)
    {
        ArgumentNullException.ThrowIfNull(machine);
        string[] replaced = [WellKnownSids.LocalSystem, WellKnownSids.Administrators, accountSid];
        var kept = (machine.AccessControl.Read(dir)?.Dacl ?? [])
            .Where(e => !e.Inheritance.HasFlag(AceInheritance.Inherited) &&
                        !replaced.Contains(e.Sid, StringComparer.OrdinalIgnoreCase));
        machine.AccessControl.Protect(dir,
        [
            .. kept, WellKnown.Tree(WellKnownSids.LocalSystem, WellKnown.FullMask), WellKnown.Tree(WellKnownSids.Administrators, WellKnown.FullMask),
            WellKnown.Tree(accountSid, accountMask),
        ]);
    }

    /// <summary><c>icacls &lt;dir&gt; /setowner Administrators /T /L</c>, then <c>&lt;dir&gt;\* /reset /T /L</c>: nothing below keeps an owner or an entry of its own.</summary>
    public static void OwnedByAdministrators(InstallMachine machine, string dir)
    {
        ArgumentNullException.ThrowIfNull(machine);
        machine.AccessControl.SetOwnerTree(dir, WellKnownSids.Administrators);
        machine.AccessControl.ResetBelow(dir);
    }

    public static void Make(InstallMachine machine, string dir)
    {
        ArgumentNullException.ThrowIfNull(machine);
        if (machine.Files.Stat(dir) is null)
            machine.Files.CreateDirectory(dir);
    }

    public static bool IsLink(InstallMachine machine, string dir)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return machine.Files.Stat(dir) is { IsReparsePoint: true } || machine.Links.Read(dir) is not null;
    }

    private static List<string> OwnedInData(ResolvedOptions o)
    {
        return [Path.Join(o.DataDir, "data"), Path.Join(o.DataDir, "secrets"), .. o.BackupInData ? new[] { o.BackupDir } : []];
    }
}
