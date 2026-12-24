using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Grants;

/// <summary>
///     The hub account's <c>(OI)(NP)R</c> on the agent usage snapshot's directory: the files directly in it, never its
///     subdirectories.
/// </summary>
public static class AgentUsageGrant
{
    /// <summary>Null when the settings are acceptable, or none are configured.</summary>
    public static string? Refusal(GrantGuard guard, string? snapshot, string? task, IReadOnlyList<string> hubDirs, IOptionNames names)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(hubDirs);
        ArgumentNullException.ThrowIfNull(names);
        if (string.IsNullOrEmpty(snapshot))
            return string.IsNullOrEmpty(task)
                ? null
                : $"{names.Flag("AgentUsageTask")} needs {names.Flag("AgentUsageSnapshot")}: the hub waits for the snapshot the task writes";
        if (snapshot.Contains('%', StringComparison.Ordinal))
            return "names an environment variable, which the hub account expands differently: write the full path";
        if (GrantPaths.NotLocalDrive(snapshot))
            return @"not a local drive path (\\?\, \??\, a share): write C:\...";
        if (!Path.IsPathFullyQualified(snapshot))
            return "not a full path";
        var full = Path.GetFullPath(snapshot);
        var dir = Path.GetDirectoryName(full);
        if (snapshot.EndsWith('\\', StringComparison.Ordinal) || snapshot.EndsWith('/', StringComparison.Ordinal) || Path.GetFileName(full).Length == 0)
            return @"names a directory: write the snapshot file (...\agent-usage.json)";
        if (dir is null || GrantPaths.IsDriveRoot(dir))
            return "its directory is a drive root";
        if (hubDirs.FirstOrDefault(h => !string.IsNullOrEmpty(h) && GrantPaths.Overlap(h, dir)) is { } hub)
            return $"its directory {dir} is in or above the hub's own {hub}";
        if (!IsPlainTaskName(task))
            return $"the task name '{task}' is not a plain name in Task Scheduler's root folder (letters, digits, . _ -)";
        dir = dir.TrimEnd('\\');
        if (guard.Refusal(dir) is { } refusal)
            return $"its directory {dir}: {refusal}";
        return guard.IsDirectory(dir) ? DirectoryRefusal(guard, dir, Path.GetFileName(full)) : null;
    }

    /// <summary>What to do about a missing snapshot directory.</summary>
    public static string RunTaskFirst(string? task, IOptionNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return $"run the scheduled task of {names.Flag("AgentUsageTask")} once first (Start-ScheduledTask {task})";
    }

    /// <summary>A skip blocks the run.</summary>
    public static PlannedGrant Plan(GrantGuard guard, string snapshot, string accountSid, IReadOnlyList<string> accountSids)
    {
        ArgumentNullException.ThrowIfNull(guard);
        var dir = Directory(snapshot);
        var leaf = Path.GetFileName(snapshot);
        var request = new GrantRequest(dir, PlannedGrant.FilesKind, GrantSpec.Files, accountSid, accountSids,
            $"agent usage snapshot {leaf} (AgentUsage__Snapshot): the Agents page reads it; the files directly in the directory, not its subdirectories");
        var entry = GrantEntries.Plan(guard, request, guard.Refusal(dir));
        if (entry.Action != GrantAction.Skip && DirectoryRefusal(guard, entry.Path, leaf) is { } crowded)
            entry = entry.Skipped(crowded);
        return entry.Action == GrantAction.Skip ? entry with { Blocks = true } : entry;
    }

    /// <summary>Without a snapshot, every logged agent usage grant is stale.</summary>
    public static Func<GrantRow, bool> StaleFilter(string? snapshot)
    {
        var keep = string.IsNullOrEmpty(snapshot) ? null : Directory(snapshot);
        return row => string.Equals(row.Kind, PlannedGrant.FilesKind, StringComparison.Ordinal) && string.Equals(row.SpecText, GrantSpec.Files.Text, StringComparison.Ordinal) &&
                      !(keep is not null && GrantPaths.Same(row.Path, keep));
    }

    private static string Directory(string snapshot)
    {
        return (Path.GetDirectoryName(Path.GetFullPath(snapshot)) ?? snapshot).TrimEnd('\\');
    }

    private static bool IsPlainTaskName(string? task)
    {
        return !string.IsNullOrEmpty(task) && task.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
    }

    /// <summary>Allows only the snapshot and the exporter's <c>&lt;snapshot&gt;.&lt;pid&gt;.&lt;ms&gt;.tmp</c> files.</summary>
    private static string? DirectoryRefusal(GrantGuard guard, string dir, string leaf)
    {
        var files = guard.Machine.Files;
        if (!guard.IsDirectory(dir))
            return null;
        IReadOnlyList<string> entries;
        try
        {
            entries = files.List(dir);
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return $"its directory {dir} cannot be listed ({e.Message.Trim()})";
        }

        List<string> other =
        [
            .. entries.Select(p => (Name: Path.GetFileName(p), Directory: guard.IsDirectory(p)))
                .Where(e => e.Directory || !(string.Equals(e.Name, leaf, StringComparison.OrdinalIgnoreCase) || IsTemp(e.Name, leaf)))
                .Select(e => e.Directory ? e.Name + "\\" : e.Name)
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
        if (other.Count == 0)
            return null;
        var more = other.Count > 5 ? $" (and {other.Count - 5} more)" : "";
        return $"its directory {dir} holds {string.Join(", ", other.Take(5))}{more} besides the snapshot and its temp files: the grant would let the hub account list the directory and read the files directly in it - give the snapshot a directory of its own (<profile>\\.claude\\agent-usage\\agent-usage.json)";
    }

    private static bool IsTemp(string name, string leaf)
    {
        if (!name.StartsWith(leaf + ".", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            return false;
        var middle = name[(leaf.Length + 1)..^4].Split('.');
        return middle.Length == 2 && middle.All(p => p.Length > 0 && p.All(char.IsAsciiDigit));
    }
}
