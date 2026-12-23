namespace AgentsHub.Install.Grants;

/// <summary>
///     The hub account's read and execute on the hook journal's directory: it replaces the account's entries and is not
///     logged; never a write right, never through a link.
/// </summary>
public static class HookJournalGrant
{
    /// <summary>Set only by the installer; refused in a config file.</summary>
    public const string ManagedKey = "HookPerf__Journal";

    /// <summary>The hooks write month files beside it.</summary>
    public const string FileName = "hook-runs.jsonl";

    public static string SettingLine(string dir)
    {
        return $"{ManagedKey}={Path.Combine(dir, FileName)}";
    }

    public static string Line(string dir, string sid)
    {
        return $"icacls.exe \"{dir}\" /grant:r \"*{sid}:{GrantSpec.TreeExecute.Text}\" /Q";
    }

    /// <summary>Refused before anything changes: not a full path, overlapping a hub directory, or a link.</summary>
    public static string? Refusal(GrantGuard guard, string? dir, IReadOnlyList<string> hubDirs)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(hubDirs);
        if (string.IsNullOrEmpty(dir) || !Path.IsPathFullyQualified(dir))
            return $"'{dir}' is not a full path";
        var full = GrantPaths.Full(dir);
        if (hubDirs.FirstOrDefault(h => !string.IsNullOrEmpty(h) && GrantPaths.Overlap(full, h)) is { } hub)
            return $"it is, lies in or holds the hub's directory {GrantPaths.Full(hub)}";
        return guard.Machine.Files.Stat(full) is { IsReparsePoint: true } || guard.Machine.Links.Read(full) is not null
            ? $"{full} is a link; refusing to grant the hub account access through it"
            : null;
    }

    public static GrantRun Apply(GrantGuard guard, string dir, string sid)
    {
        ArgumentNullException.ThrowIfNull(guard);
        var files = guard.Machine.Files;
        if (files.Stat(dir) is null)
            files.CreateDirectory(dir);
        if (files.Stat(dir) is { IsReparsePoint: true } || guard.Machine.Links.Read(dir) is not null)
            return new GrantRun([], $"hook journal directory {dir} is a link; refusing to grant the hub account access through it");
        guard.Machine.AccessControl.GrantReplacing(dir, GrantSpec.TreeExecute.EntryFor(sid));
        return new GrantRun([$"hook journal: granted read and execute on {dir}"], null);
    }
}
