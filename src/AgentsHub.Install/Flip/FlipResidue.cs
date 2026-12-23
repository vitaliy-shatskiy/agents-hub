using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Flip;

/// <summary>
///     What under a flip directory the hub account still owns or may write, or what cannot be read. After a revoke, an
///     unrecorded entry with entries of its own counts too: one for a group the account belongs to would keep its write
///     right.
/// </summary>
internal static class FlipResidue
{
    public static IReadOnlyList<string> Lines(InstallMachine machine, string directory, string sid, IReadOnlySet<string>? recorded = null)
    {
        // an entry named twice gets one line, in the order first named
        List<string> order = [];
        Dictionary<string, List<string>> found = new(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in FlipTree.Walk(machine, directory))
        {
            if (Problems(entry, sid, recorded) is not { Count: > 0 } problems)
                continue;
            if (!found.TryGetValue(entry.Path, out var all))
            {
                found[entry.Path] = all = [];
                order.Add(entry.Path);
            }

            all.AddRange(problems);
        }

        return [.. order.Select(p => $"{p}: {string.Join("; ", found[p])}")];
    }

    /// <summary>Names what to fix and the run to repeat; no command line to paste.</summary>
    public static string Remedy(string sid, string then)
    {
        return $"fix the entries named (remove the entries of the hub account {sid}; give an entry it owns its owner back), then {then}";
    }

    private static List<string> Problems(TreeEntry entry, string sid, IReadOnlySet<string>? recorded)
    {
        if (entry.Error is not null)
            return [$"{entry.Error}: whether the hub account has a right on it is not known"];
        if (FlipSddl.Parse(entry.Access) is not { } acl)
            return [$"its access list cannot be read (not an access list this installer reads: {entry.Access})"];
        List<string> why = [.. FlipSddl.WriteProblems(entry.Owner, acl, sid)];
        if (recorded is not null && !recorded.Contains(entry.Path) && acl.Aces.Where(a => !a.Inherited).ToList() is { Count: > 0 } own)
            why.Add($"made while flipped, with entries of its own ({string.Concat(own.Select(a => a.Text))}): remove them so it inherits its directory's list");
        return why;
    }
}
