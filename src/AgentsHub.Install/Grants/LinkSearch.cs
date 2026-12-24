using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Grants;

/// <summary>
///     The directory links inside a root, searched level by level without following any (a recursive listing would walk
///     through them); a target's own links are searched too, each directory once.
/// </summary>
internal static class LinkSearch
{
    public static IEnumerable<LinkFound> Inside(GrantGuard guard, string root, int cap)
    {
        var files = guard.Machine.Files;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        var start = GrantPaths.Full(root);
        queue.Enqueue(start);
        seen.Add(start);
        while (queue.Count > 0)
        {
            if (seen.Count >= cap)
            {
                yield return new LinkFound(root, null, true);
                yield break;
            }

            foreach (var entry in Listing(guard, queue.Dequeue()))
            {
                if (Visit(guard, files, entry, seen, queue) is { } found)
                    yield return found;
            }
        }
    }

    private static LinkFound? Visit(GrantGuard guard, Machine.IFiles files, string entry, HashSet<string> seen, Queue<string> queue)
    {
        if (!guard.IsLink(entry))
        {
            if (files.Stat(entry) is { IsDirectory: true } && seen.Add(entry))
                queue.Enqueue(entry);
            return null;
        }

        var target = guard.Resolve(entry).Real;
        if (target is not null && guard.IsDirectory(target) && seen.Add(target))
            queue.Enqueue(target);
        return new LinkFound(entry, target, false);
    }

    // an unreadable directory is skipped, not an error
    private static IReadOnlyList<string> Listing(GrantGuard guard, string directory)
    {
        try
        {
            return guard.Machine.Files.List(directory);
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return [];
        }
    }
}
