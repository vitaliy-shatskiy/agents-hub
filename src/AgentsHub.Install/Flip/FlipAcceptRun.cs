using AgentsHub.Install.Lock;

namespace AgentsHub.Install.Flip;

/// <summary>
///     <c>aghub install flip-accept &lt;entry&gt;</c>: keeps an owner's change made while flipped, by making the entry's current
///     list its record; no access list is changed. Exit 2 bad value or lock held, 1 refused, else 0.
/// </summary>
public static class FlipAcceptRun
{
    public static VerbRun Run(FlipSetup setup, string? entry, bool apply)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (string.IsNullOrWhiteSpace(entry))
            return VerbRun.Block(VerbRun.Blocked, "flip-accept takes an entry's full path, and the value given is empty");
        if (!Path.IsPathFullyQualified(entry))
            return VerbRun.Block(VerbRun.Blocked, "flip-accept takes a full path");
        var lookup = Accepted(setup, setup.ReadLog(), entry, out var access);
        if (lookup.Refusal is not null)
            return VerbRun.Block(VerbRun.Remains, lookup.Refusal);
        var said = $"the record of the flip grant on {PathData.Format(lookup.Row!.Path)} takes the list of {PathData.Format(lookup.Entry!.Path)} as it is now " + // a lookup without a refusal has both
                   $"({access}): flip-revoke leaves it as it is";
        if (!apply)
            return new VerbRun(VerbRun.Clean, [$"[flip] would accept: {said}", VerbRun.DryRunLine]);
        var locker = new InstallLock(setup.Machine);
        if (locker.Enter(setup.LockPath) is LockHeld held)
            return VerbRun.Block(VerbRun.Blocked, held.Reason);
        try
        {
            var log = setup.ReadLog();
            // the record and the list are read again under the lock
            var locked = Accepted(setup, log, entry, out var now);
            if (locked.Refusal is not null)
                return VerbRun.Block(VerbRun.Remains, locked.Refusal);
            FlipRecord.Accept(locked.Row!, locked.Entry!.Path, now!); // a lookup without a refusal has both, and Accepted read the list
            log.Save();
            return new VerbRun(VerbRun.Clean, [$"[flip] accepted: {said}"]);
        }
        finally
        {
            locker.Exit(setup.LockPath);
        }
    }

    private static RecordedLookup Accepted(FlipSetup setup, Grants.InstallLog log, string entry, out string? access)
    {
        access = null;
        var lookup = RecordedLookup.Find(setup, log, entry);
        if (lookup.Refusal is not null)
            return lookup;
        var read = FlipTree.Read(setup.Machine, lookup.Entry!.Path); // a lookup without a refusal has its entry
        access = read.Access;
        return access is null ? lookup with { Refusal = $"the list of {PathData.Format(lookup.Entry.Path)} cannot be read: {read.Error}" } : lookup;
    }
}
