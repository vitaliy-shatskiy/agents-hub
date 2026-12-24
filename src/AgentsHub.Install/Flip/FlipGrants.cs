using AgentsHub.Install.Grants;

namespace AgentsHub.Install.Flip;

/// <summary>
///     Modify for the hub account on one memory directory a flip writes. The tree is recorded and the row logged pending
///     before the write, and the directory's list is read back after.
/// </summary>
public static class FlipGrants
{
    public const string Why = "flip: the hub writes this directory's card files";

    public static FlipPlan Plan(GrantGuard guard, string directory, IReadOnlyList<MemoryRoot> roots, string sid, IReadOnlyList<string> sids)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(roots);
        var refusal = guard.Refusal(directory, [], true, guard.Places.Protected);
        var path = refusal is null ? GrantPaths.Full(directory) : directory;
        if (refusal is null)
        {
            // compared by real paths: a root reached through a link holds what lies at its target
            List<string> configured =
            [
                .. roots.Select(r => r.Path).OfType<string>()
                    .Where(p => Path.IsPathFullyQualified(p) && !GrantPaths.NotLocalDrive(p))
                    .Select(p => guard.Resolve(p).Real ?? GrantPaths.Full(p)),
            ];
            if (!configured.Exists(c => GrantPaths.IsOrContains(c, path)))
                refusal = $"neither a configured memory root nor inside one ({(configured.Count > 0 ? string.Join("; ", configured) : "none configured")})";
        }

        var entry = GrantEntries.Plan(guard, new GrantRequest(path, PlannedGrant.DirectoryKind, GrantSpec.TreeModify, sid, sids, Why), refusal);
        if (entry.Action == GrantAction.Skip)
            return new FlipPlan(entry, []);
        var read = FlipTree.Read(guard.Machine, path);
        if (FlipSddl.Parse(read.Access) is not { } acl)
            return new FlipPlan(entry.Skipped($"its access list cannot be read ({read.Error ?? read.Access})", true), []);
        entry = FlipSddl.HasModify(acl, sid)
            ? entry with { Action = GrantAction.Present, Reason = "the hub account has Modify by its own entry already" }
            : entry with { Action = GrantAction.Grant, Reason = null };
        List<string> links =
        [
            .. LinkSearch.Inside(guard, path, MemoryRootGrants.LinkSearchCap).Select(l => l.Capped
                ? $"more than {MemoryRootGrants.LinkSearchCap} directories: links below them not searched"
                : $"{l.Link} -> {l.Target ?? "(its target cannot be resolved)"}"),
        ];
        return new FlipPlan(entry, links);
    }

    /// <summary>
    ///     A grant records the tree as what its revoke puts back, so it is refused while the hub account already owns or may
    ///     write anything under the directory, or has a Modify entry there that no record covers.
    /// </summary>
    public static FlipCheck Check(FlipSetup setup, InstallLog log, FlipPlan plan)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(plan);
        var grant = plan.Grant;
        if (grant.Action is not (GrantAction.Grant or GrantAction.Present))
            return new FlipCheck(null, false);
        var row = log.Rows.FirstOrDefault(r => FlipRecord.IsFlipOn(r, grant.Path, grant.Sid));
        if (grant.Action == GrantAction.Present)
        {
            if (row is null)
                return new FlipCheck($"the hub account has Modify on {grant.Path} by an entry no record in {log.Path} covers (made by hand, or its record lost), " +
                                     $"which no revoke would take back: remove the hub account's Modify entry on {PathData.Format(grant.Path)} (account {grant.Sid}), then flip-grant again",
                    false);
            return new FlipCheck(null, FlipRecord.After(row) is null);
        }

        var residue = FlipResidue.Lines(setup.Machine, grant.Path, grant.Sid);
        if (residue.Count == 0)
            return new FlipCheck(null, false);
        var then = row is not null
            ? $"flip-revoke on {PathData.Format(grant.Path)} again (the record of the earlier grant stays until a revoke ends clean), then flip-grant"
            : "flip-grant again";
        return new FlipCheck($"under {grant.Path} the hub account already owns or may write {residue.Count} {(residue.Count == 1 ? "entry" : "entries")}, " +
                             $"which a new record would keep as the owner's: {string.Join(" | ", residue)}; {FlipResidue.Remedy(grant.Sid, then)}", false);
    }

    /// <summary>
    ///     The caller holds the install lock and passed <see cref="Check" />. An entry that cannot be read refuses the grant
    ///     with nothing recorded. A present grant whose record has no list after it gets that list.
    /// </summary>
    public static GrantRun Apply(FlipSetup setup, InstallLog log, FlipPlan plan)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(plan);
        var grant = plan.Grant;
        var machine = setup.Machine;
        if (grant.Action == GrantAction.Present)
            return Complete(setup, log, grant);
        if (grant.Action != GrantAction.Grant)
            return new GrantRun([], $"no grant on {grant.Path}: {grant.Reason}");
        if (setup.Guard.Refusal(grant.Path) is { } again)
            return new GrantRun([$"NOT GRANTED, refused when applying: {grant.Path} {again}"], $"refused when applying, nothing was granted on: {grant.Path}: {again}");
        var tree = FlipTree.Walk(machine, grant.Path).ToList();
        if (tree.Find(e => e.Error is not null) is { } unreadable)
            return new GrantRun([], $"the tree of {grant.Path} cannot be recorded: {unreadable.Path}: {unreadable.Error}; nothing was changed");
        if (FlipSddl.Parse(tree[0].Access) is not { } acl)
            return new GrantRun([], $"the access list of {grant.Path} is not one this installer reads ({tree[0].Access}); nothing was changed");
        foreach (var old in log.Rows.Where(r => FlipRecord.IsFlipOn(r, grant.Path, grant.Sid)).ToList())
            log.Remove(old);
        var row = GrantRow.Create(grant, machine.Time.GetUtcNow());
        FlipRecord.Start(row, [.. tree.Select(e => new RecordedEntry(e.Path, e.Owner!, e.Access!))]); // no error row: each has both
        log.Add(row);
        log.Save();
        machine.AccessControl.WritePropagated(grant.Path, FlipSddl.WithModify(acl, grant.Sid));
        var after = FlipTree.Read(machine, grant.Path).Access;
        if (after is null || FlipSddl.Parse(after) is not { } written || !FlipSddl.HasModify(written, grant.Sid))
            return new GrantRun([], $"the grant on {grant.Path} is not in its access list after {grant.Line}");
        FlipRecord.Complete(row, after);
        log.Save();
        return new GrantRun([$"granted and read back: {grant.Path}"], null);
    }

    private static GrantRun Complete(FlipSetup setup, InstallLog log, PlannedGrant grant)
    {
        var row = log.Rows.FirstOrDefault(r => FlipRecord.IsFlipOn(r, grant.Path, grant.Sid));
        if (row is null || FlipRecord.After(row) is not null)
            return new GrantRun([], null);
        if (FlipTree.Read(setup.Machine, grant.Path).Access is not { } after)
            return new GrantRun([], $"the access list of {grant.Path} cannot be read: the record stays incomplete");
        FlipRecord.Complete(row, after);
        log.Save();
        return new GrantRun([$"completed the record of a grant a run cut short: {grant.Path}"], null);
    }
}
