using AgentsHub.Install.Grants;
using AgentsHub.Install.Lock;

namespace AgentsHub.Install.Flip;

/// <summary>
///     <c>aghub install flip-grant &lt;dir&gt;</c>: no build, backup or restart. With apply, the check runs again on the log read
///     under the install lock. Exit 2 blocked (nothing changed), 1 the grant failed, 0 done or the dry run.
/// </summary>
public static class FlipGrantRun
{
    public static VerbRun Run(FlipSetup setup, IReadOnlyList<MemoryRoot> roots, string? directory, bool apply)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (string.IsNullOrWhiteSpace(directory))
            return VerbRun.Block(VerbRun.Blocked, "flip-grant takes a directory's full path, and the value given is empty");
        var plan = FlipGrants.Plan(setup.Guard, directory, roots, setup.AccountSid, setup.AccountSids);
        var grant = plan.Grant;
        List<string> lines = [];
        switch (grant.Action)
        {
            case GrantAction.Grant:
                lines.Add($"[flip] grant modify: {grant.Line}   # {grant.Why}");
                break;
            case GrantAction.Present:
                lines.Add($"[flip] nothing to grant on {grant.Path}: {grant.Reason}");
                break;
            default:
                return VerbRun.Block(VerbRun.Blocked, $"no grant on {grant.Path}: {grant.Reason}");
        }

        var check = FlipGrants.Check(setup, setup.ReadLog(), plan);
        if (check.Refusal is not null)
            return VerbRun.Block(VerbRun.Blocked, check.Refusal);
        if (check.Completes)
            lines.Add($"[flip] completes the record of a grant a run cut short after it was made: the access list of {grant.Path} after it");
        lines.AddRange(grant.Deny.Select(d => $"[flip] deny entry, left alone: {d}"));
        lines.AddRange(plan.Links.Select(l => $"[flip] link inside, NOT reached by the grant (memory flip refuses a card behind it): {l}"));
        lines.Add($"[flip] logged in {setup.LogPath} before it is applied and read back after; undo: aghub install flip-revoke with this directory " +
                  "(after aghub memory unflip --dir <it> --write)");
        if (!apply)
            return new VerbRun(VerbRun.Clean, [.. lines, VerbRun.DryRunLine]);
        var locker = new InstallLock(setup.Machine);
        if (locker.Enter(setup.LockPath) is LockHeld held)
            return VerbRun.Block(VerbRun.Blocked, held.Reason);
        try
        {
            var log = setup.ReadLog();
            if (FlipGrants.Check(setup, log, plan).Refusal is { } now)
                return VerbRun.Block(VerbRun.Blocked, now);
            var run = FlipGrants.Apply(setup, log, plan);
            lines.AddRange(run.Lines.Select(l => $"[flip] {l}"));
            if (run.Failure is not null)
                return new VerbRun(VerbRun.Remains, [.. lines, $"failed: {run.Failure}"]);
        }
        finally
        {
            locker.Exit(setup.LockPath);
        }

        lines.Add($"done: the account has Modify on {PathData.Format(grant.Path)}. Next, as the owner: aghub memory roundtrip --dir <it>, " +
                  "then aghub memory flip --dir <it> --write");
        return new VerbRun(VerbRun.Clean, lines);
    }
}
