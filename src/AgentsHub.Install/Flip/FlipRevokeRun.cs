using AgentsHub.Install.Grants;
using AgentsHub.Install.Lock;

namespace AgentsHub.Install.Flip;

/// <summary>
///     <c>aghub install flip-revoke &lt;dir&gt;</c>: refused unless the hub proves the directory unflipped; with no recorded
///     grant the tree is only read. Exit 2 bad value or lock held, 1 still flipped (or unknown) or a REMAINS line, else 0.
///     A refusal changes nothing.
/// </summary>
public static class FlipRevokeRun
{
    public static async Task<VerbRun> RunAsync(FlipSetup setup, FlipAsk ask, string? directory, bool apply, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(ask);
        if (string.IsNullOrWhiteSpace(directory))
            return VerbRun.Block(VerbRun.Blocked, "flip-revoke takes a directory's full path, and the value given is empty");
        if (!Path.IsPathFullyQualified(directory))
            return VerbRun.Block(VerbRun.Blocked, $"flip-revoke {PathData.Format(directory)} is not a full path");
        var stillFlipped = await FlipState.RecordRefusalsAsync(setup.ReadLog(), ask, directory, setup.AccountSid, ct).ConfigureAwait(false);
        if (stillFlipped.Count > 0)
            return new VerbRun(VerbRun.Remains, [.. stillFlipped.Select(w => $"blocked: {w}; nothing was changed")]);
        var locker = new InstallLock(setup.Machine);
        if (apply && locker.Enter(setup.LockPath) is LockHeld held)
            return VerbRun.Block(VerbRun.Blocked, held.Reason);
        IReadOnlyList<string> lines;
        try
        {
            lines = Revoke(setup, directory, apply);
        }
        finally
        {
            if (apply)
                locker.Exit(setup.LockPath);
        }

        return new VerbRun(VerbRun.ExitOf(lines), [.. lines.Select(l => $"[flip] {l}"), .. apply ? Array.Empty<string>() : [VerbRun.DryRunLine]]);
    }

    /// <summary>
    ///     Removes the grant on the log read now. A recorded directory that is gone keeps its record: the moved tree keeps
    ///     its Modify.
    /// </summary>
    public static IReadOnlyList<string> Revoke(FlipSetup setup, string directory, bool apply)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var path = GrantPaths.Full(directory);
        var log = setup.ReadLog();
        var machine = setup.Machine;
        if (!log.Rows.Any(r => FlipRecord.IsFlipOn(r, path, setup.AccountSid)))
        {
            List<string> lines = [$"no Modify grant on {path} is in {log.Path}: nothing to remove"];
            if (machine.Files.Stat(path) is not { IsDirectory: true })
                return lines;
            var residue = FlipResidue.Lines(machine, path, setup.AccountSid);
            lines.AddRange(residue.Select(l => $"REMAINS: {l}"));
            if (residue.Count > 0)
                lines.Add($"no record covers these: {FlipResidue.Remedy(setup.AccountSid, "flip-revoke again")}");
            return lines;
        }

        if (machine.Files.Stat(path) is null)
            return [$"REMAINS: grant on {path}: the path is gone (moved or renamed?), and a moved tree keeps its Modify; its record stays: " +
                    "put the directory back where it was, then flip-revoke again"];
        return GrantRemover.Remove(setup.Guard, log, r => FlipRecord.IsFlipOn(r, path, setup.AccountSid), apply,
            FlipRestore.Revoker(setup.Guard)).Lines;
    }
}
