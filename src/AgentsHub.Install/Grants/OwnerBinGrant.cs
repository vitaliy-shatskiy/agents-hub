using System.Globalization;

namespace AgentsHub.Install.Grants;

/// <summary>
///     The owner's user <c>(OI)(CI)RX</c> on <c>&lt;DataDir&gt;\bin</c> alone, since aghub runs from non-elevated processes. A
///     reclose resets every entry below <c>&lt;DataDir&gt;</c>, so the grant is made again after it.
/// </summary>
public static class OwnerBinGrant
{
    private static readonly string[] ClosedNames = ["data", "secrets", "preswap", "failed-swap", "preflight"];

    private const string Why = "D183: aghub runs from a non-elevated process of the owner (owner-only operations are still refused at the pipe)";

    public static IReadOnlyList<string> ClosedToOwner(string dataDir, string? backupDir, string? queueDir)
    {
        return
        [
            .. ClosedNames.Select(d => Path.Combine(dataDir, d)),
            .. new[] { backupDir, queueDir }.OfType<string>(),
        ];
    }

    /// <summary>Only exactly <c>&lt;DataDir&gt;\bin</c>, holding no closed directory, passes.</summary>
    public static string? Refusal(string path, string dataDir, IReadOnlyList<string> closed)
    {
        ArgumentNullException.ThrowIfNull(closed);
        if (!Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(dataDir))
            return "not a full path";
        var bin = Path.Combine(GrantPaths.Full(dataDir), "bin");
        var full = GrantPaths.Full(path);
        if (!GrantPaths.Same(full, bin))
            return $"only {bin} gets the owner's read and execute, not {full}";
        var hit = closed.FirstOrDefault(d => !string.IsNullOrEmpty(d) && GrantPaths.Overlap(full, d));
        return hit is null ? null : $"{full} and {hit}, which stays closed to the owner's user, are one or hold each other";
    }

    public static PlannedGrant Plan(GrantGuard guard, string dataDir, string? ownerSid, IReadOnlyList<string> closed)
    {
        ArgumentNullException.ThrowIfNull(guard);
        var path = Path.Combine(GrantPaths.Full(dataDir), "bin");
        var refusal = string.IsNullOrEmpty(ownerSid) ? "the owner's user is not known (Hub__OwnerSid)" : Refusal(path, dataDir, closed);
        var sid = ownerSid ?? "";
        var entry = GrantEntries.Plan(guard, new GrantRequest(path, PlannedGrant.DirectoryKind, GrantSpec.TreeExecute, sid, [sid], Why), refusal);
        if (entry.Action == GrantAction.Skip)
            return entry with { Blocks = true };
        var dacl = guard.Machine.AccessControl.Read(path)?.Dacl;
        if (AccessReading.HasOwn(dacl, sid, GrantSpec.TreeExecute))
            return entry with { Action = GrantAction.Present, Reason = "the owner's user has read and execute by his own entry already" };
        var own = AccessReading.OwnAllows(dacl, sid);
        if (own.Count > 0)
            return entry.Skipped(
                $"the owner's user has an entry of his own on it ({string.Join("; ", own.Select(e => string.Create(CultureInfo.InvariantCulture, $"0x{e.Mask:X} {e.Inheritance}")))}), short of read and execute for everything below: icacls would merge the grant into it and the uninstall would take both - remove his entry on [{path}] (icacls \"<entry>\" /remove:g *{sid}), then run again",
                true);
        return entry with { Action = GrantAction.Grant, Reason = null };
    }

    /// <summary>For a <c>bin</c> a first install's publish will make: the directory is not there yet, so it is not read.</summary>
    public static PlannedGrant PlanAfterPublish(string dataDir, string? ownerSid, IReadOnlyList<string> closed)
    {
        var path = Path.Combine(GrantPaths.Full(dataDir), "bin");
        var refusal = string.IsNullOrEmpty(ownerSid) ? "the owner's user is not known (Hub__OwnerSid)" : Refusal(path, dataDir, closed);
        var entry = new PlannedGrant(path, PlannedGrant.DirectoryKind, GrantSpec.TreeExecute, ownerSid ?? "", Why, GrantAction.Grant,
            null, [], false, false);
        return refusal is null ? entry : entry.Skipped(refusal, true);
    }

    /// <summary><paramref name="close" /> resets every entry below the data directory, so the grant is made after it.</summary>
    public static GrantRun Reclose(GrantGuard guard, InstallLog log, Action close, string dataDir, string ownerSid, IReadOnlyList<string> closed)
    {
        ArgumentNullException.ThrowIfNull(close);
        close();
        var plan = Plan(guard, dataDir, ownerSid, closed);
        List<string> lines = [$"after the reclose: {GrantLines.OwnerBin(plan)}"];
        if (plan.Action == GrantAction.Skip)
            return new GrantRun(lines, $"the owner's grant on {plan.Path} is not made again after the reclose: {plan.Reason}");
        var run = GrantApplier.Apply(guard, log, [plan], [ownerSid]);
        return new GrantRun([.. lines, .. run.Lines.Select(l => "after the reclose: " + l)], run.Failure);
    }
}
