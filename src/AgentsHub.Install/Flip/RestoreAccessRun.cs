using AgentsHub.Install.Lock;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Flip;

/// <summary>
///     <c>aghub install restore-access &lt;entry&gt;</c>: writes back the access list the install log recorded for an entry
///     the flip revoke left - read from the log, never from the command line. Exit 2 bad value or lock held, 1 refused or
///     a REMAINS line, else 0.
/// </summary>
public static class RestoreAccessRun
{
    public static async Task<VerbRun> RunAsync(FlipSetup setup, FlipAsk ask, string? entry, bool apply, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(ask);
        if (string.IsNullOrWhiteSpace(entry))
            return VerbRun.Block(VerbRun.Blocked, "restore-access takes an entry's full path, and the value given is empty");
        if (!Path.IsPathFullyQualified(entry))
            return VerbRun.Block(VerbRun.Blocked, "restore-access takes a full path");
        var lookup = RecordedLookup.Find(setup, setup.ReadLog(), entry);
        if (lookup.Refusal is not null)
            return VerbRun.Block(VerbRun.Remains, lookup.Refusal);
        if (await FlipState.StillFlippedRefusalAsync(lookup.Row!.Path, ask, ct).ConfigureAwait(false) is { } flipped) // a lookup without a refusal has its row
            return VerbRun.Block(VerbRun.Remains, flipped);
        if (!apply)
            return new VerbRun(VerbRun.Clean, [$"[restore] {DryRun(setup, lookup.Entry!)}", VerbRun.DryRunLine]); // and its entry
        var locker = new InstallLock(setup.Machine);
        if (locker.Enter(setup.LockPath) is LockHeld held)
            return VerbRun.Block(VerbRun.Blocked, held.Reason);
        try
        {
            // read again under the lock: another run may have replaced the record since
            var locked = RecordedLookup.Find(setup, setup.ReadLog(), entry);
            if (locked.Refusal is not null)
                return VerbRun.Block(VerbRun.Remains, locked.Refusal);
            var line = Write(setup, locked.Entry!); // a lookup without a refusal has its entry
            return new VerbRun(VerbRun.ExitOf([line]), [$"[restore] {line}"]);
        }
        finally
        {
            locker.Exit(setup.LockPath);
        }
    }

    private static string OwnerText(FlipSetup setup, RecordedEntry entry)
    {
        return entry.Owner.Length > 0 && !string.Equals(entry.Owner, setup.AccountSid, StringComparison.OrdinalIgnoreCase)
            ? $"; owner {entry.Owner} where the hub account owns it"
            : "";
    }

    private static string DryRun(FlipSetup setup, RecordedEntry entry)
    {
        return $"would write the access list recorded before the flip grant to {PathData.Format(entry.Path)}: {entry.Access}{OwnerText(setup, entry)}";
    }

    private static string Write(FlipSetup setup, RecordedEntry entry)
    {
        var acl = setup.Machine.AccessControl;
        try
        {
            acl.WriteEntry(entry.Path, entry.Access);
            if (OwnerText(setup, entry).Length > 0 &&
                string.Equals(FlipTree.Read(setup.Machine, entry.Path).Owner, setup.AccountSid, StringComparison.OrdinalIgnoreCase))
                acl.SetOwner(entry.Path, entry.Owner);
            return string.Equals(FlipTree.Read(setup.Machine, entry.Path).Access, entry.Access, StringComparison.Ordinal)
                ? $"wrote the recorded access list to {PathData.Format(entry.Path)}"
                : $"REMAINS: {PathData.Format(entry.Path)}: its access list read back differs from the recorded one";
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return $"REMAINS: {PathData.Format(entry.Path)}: ({e.Message.Trim()})";
        }
    }
}
