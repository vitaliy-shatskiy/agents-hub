using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Flip;

/// <summary>
///     A flip directory and every entry below it, the directory first; a link is read as itself and never followed.
///     Nothing is skipped (default deny): what cannot be read or listed gives a row with the reason.
/// </summary>
internal static class FlipTree
{
    public static IEnumerable<TreeEntry> Walk(InstallMachine machine, string directory)
    {
        var queue = new Queue<string>();
        queue.Enqueue(directory);
        while (queue.Count > 0)
        {
            var path = queue.Dequeue();
            yield return Read(machine, path);
            var (entries, unlisted) = List(machine, path);
            if (unlisted is not null)
                yield return new TreeEntry(path, null, null, unlisted);
            foreach (var entry in entries)
            {
                var (listed, unknown) = IsListed(machine, entry);
                if (unknown is not null)
                    yield return new TreeEntry(entry, null, null, unknown);
                else if (listed)
                    queue.Enqueue(entry);
                else
                    yield return Read(machine, entry);
            }
        }
    }


    private static (IReadOnlyList<string> Entries, string? Error) List(InstallMachine machine, string path)
    {
        try
        {
            return (machine.Files.List(path), null);
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return ([], $"what is in it cannot be listed ({e.Message.Trim()})");
        }
    }

    /// <summary>A directory that is a reparse point is not listed.</summary>
    private static (bool Listed, string? Error) IsListed(InstallMachine machine, string entry)
    {
        try
        {
            return (machine.Files.Stat(entry) is { IsDirectory: true, IsReparsePoint: false }, null);
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return (false, $"what it is cannot be read ({e.Message.Trim()})");
        }
    }

    public static TreeEntry Read(InstallMachine machine, string path)
    {
        try
        {
            var facts = machine.AccessControl.Read(path);
            if (facts is null)
                return new TreeEntry(path, null, null, "its access list cannot be read (the entry is gone)");
            return FlipSddl.AccessPart(facts.Sddl) is { } access
                ? new TreeEntry(path, facts.Owner, access, null)
                : new TreeEntry(path, null, null, "its access list cannot be read (its descriptor has no access list section)");
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return new TreeEntry(path, null, null, $"its access list cannot be read ({e.Message.Trim()})");
        }
    }
}
