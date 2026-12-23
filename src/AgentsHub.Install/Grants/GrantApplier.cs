namespace AgentsHub.Install.Grants;

/// <summary>
///     Applies the planned read grants: the guard runs again just before each change, and a grant is logged pending, made,
///     read back and only then marked applied. A Modify grant is refused here.
/// </summary>
public static class GrantApplier
{
    public static GrantRun Apply(GrantGuard guard, InstallLog log, IReadOnlyList<PlannedGrant> plan, IReadOnlyList<string> holderSids)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(plan);
        List<string> lines = [];
        List<string> refused = [];
        foreach (var grant in plan.Where(g => g.Action == GrantAction.Grant))
        {
            if (!grant.Spec.IsRead)
                return new GrantRun(lines, $"{grant.Path}: a {grant.Spec.Right} grant is not made by this step (the flip verbs make Modify)");
            if (guard.Refusal(grant.Path) is { } again)
            {
                refused.Add($"{grant.Path}: {again}");
                lines.Add($"NOT GRANTED, refused when applying: {grant.Path} {again}");
                continue;
            }

            var row = log.Rows.FirstOrDefault(r => r.Matches(grant));
            if (row is null)
            {
                row = GrantRow.Create(grant, guard.Machine.Time.GetUtcNow());
                log.Add(row);
                log.Save();
            }

            guard.Machine.AccessControl.Grant(grant.Path, grant.Spec.EntryFor(grant.Sid));
            var dacl = guard.Machine.AccessControl.Read(grant.Path)?.Dacl;
            if (!AccessReading.HasOwn(dacl, grant.Sid, grant.Spec))
                return new GrantRun(lines, $"the grant on {grant.Path} is not in its access list after {grant.Line}");
            row.State = GrantRow.Applied;
            log.Save();
            var holder = grant.Holder ??
                         (string.Equals(grant.Spec.Right, GrantSpec.ReadExecuteRight, StringComparison.Ordinal) ? "the owner's user" : "the hub account");
            var readable = AccessReading.Read(dacl, holderSids).Readable;
            lines.Add($"granted and read back: {grant.Path}" +
                      (readable ? "" : $" - STILL NOT READABLE: a deny entry applies to {holder} (left alone)"));
        }

        return refused.Count > 0
            ? new GrantRun(lines, $"refused when applying, nothing was granted on: {string.Join(" | ", refused)}")
            : new GrantRun(lines, null);
    }
}
