namespace AgentsHub.Install.Grants;

/// <summary>
///     The hub account's read on each configured memory root, nothing else. The import follows a directory link inside a
///     root, so its target must lie in a configured root or the entry blocks; a link search that hits its cap blocks too.
/// </summary>
public static class MemoryRootGrants
{
    public const int LinkSearchCap = 5000;

    public static IReadOnlyList<PlannedGrant> Plan(GrantGuard guard, IReadOnlyList<MemoryRoot> roots, string accountSid,
        IReadOnlyList<string> accountSids, int linkSearchCap = LinkSearchCap)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(roots);
        IReadOnlyList<string> configured = [.. roots.Select(r => r.Path).OfType<string>().Where(p => p.Length > 0).Select(FullOrSelf)];
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<PlannedGrant> plan = [];
        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r.Path)))
        {
            var why = $"memory root {root.Index} ({(string.Equals(root.Org, "personal", StringComparison.OrdinalIgnoreCase) ? "personal" : $"work: {root.Org}")}): the import reads it";
            var refusal = guard.Refusal(root.Path!, configured, true, guard.Places.Protected);
            var path = refusal is null ? GrantPaths.Full(root.Path!) : root.Path!;
            if (!done.Add(path))
                continue;
            var entry = GrantEntries.Plan(guard,
                new GrantRequest(path, PlannedGrant.DirectoryKind, GrantSpec.Tree, accountSid, accountSids, why), refusal, true);
            plan.Add(entry);
            if (entry.Action != GrantAction.Skip)
                plan.AddRange(Links(guard, root, path, configured, done, new GrantRequest(path, PlannedGrant.DirectoryKind,
                    GrantSpec.Tree, accountSid, accountSids, why), linkSearchCap));
        }

        return plan;
    }

    private static IEnumerable<PlannedGrant> Links(GrantGuard guard, MemoryRoot root, string path, IReadOnlyList<string> configured,
        HashSet<string> done, GrantRequest request, int cap)
    {
        foreach (var link in LinkSearch.Inside(guard, path, cap))
        {
            if (link.Capped)
            {
                yield return Note(request, path, $"links inside memory root {root.Index}",
                    $"more than {cap} directories: the links below them were not searched", true);
                continue;
            }

            var name = link.Link[path.Length..].TrimStart('\\');
            var why = $"link {name} in memory root {root.Index}: the import follows it (D100)";
            if (link.Target is null)
            {
                yield return Note(request, link.Link, why, "its target cannot be resolved (the import counts the root as not fully read)", false);
                continue;
            }

            if (!done.Add("link:" + link.Target))
                continue;
            var containing = configured.FirstOrDefault(c => GrantPaths.IsOrContains(c, link.Target));
            if (containing is null)
            {
                yield return Note(request, link.Target, why,
                    $"outside every configured memory root: configure {link.Target} as a memory root (with its Org), or the hub cannot read through the link",
                    true);
                continue;
            }

            var covered = GrantEntries.Plan(guard, request with { Path = link.Target, Why = why }, null);
            yield return covered.Action == GrantAction.Skip
                ? covered
                : covered with { Action = GrantAction.Covered, Reason = $"inside the configured root {containing}, whose grant reaches it" };
        }
    }

    private static PlannedGrant Note(GrantRequest request, string path, string why, string reason, bool blocks)
    {
        return new PlannedGrant(path, PlannedGrant.DirectoryKind, request.Spec, request.Sid, why, GrantAction.Skip, reason, [], false,
            blocks);
    }

    private static string FullOrSelf(string path)
    {
        return Path.IsPathFullyQualified(path) && !GrantPaths.NotLocalDrive(path) ? GrantPaths.Full(path) : path;
    }
}
