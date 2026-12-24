using AgentsHub.Install.Grants;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Settings;

namespace AgentsHub.Install.Uninstall;

/// <summary>Why <c>--remove-data</c> does not delete a directory: a mistyped <c>--data-dir</c> never costs a folder of the user's.</summary>
internal static class DataDirRefusal
{
    /// <summary>Null when <paramref name="dataDir" /> is the hub's own directory, or is gone.</summary>
    public static string? Of(GrantGuard guard, CommandNames commands, string dataDir, IReadOnlyList<string> environment)
    {
        if (guard.Machine.Files.Stat(dataDir) is null)
            // nothing to delete: a re-run after the data went, whose registration may be gone too
            return null;
        var why = Marked(guard, dataDir, environment)
            ? Place(guard, dataDir)
            : @"does not hold the installer's layout (bin\ and data\, with the install log or data\hub.db), and no registered service names it; " +
              "if an earlier uninstall left it, delete it by hand";
        return why is null ? null : $"{dataDir} {why}: {commands.Flag("RemoveData")} does not delete it; nothing was changed, and without that option the rest is removed";
    }

    /// <summary>The registered service's directory, or the layout with a file only the hub writes: <c>bin\</c> and <c>data\</c> alone are any project's.</summary>
    private static bool Marked(GrantGuard guard, string dataDir, IReadOnlyList<string> environment)
    {
        var registered = SettingLines.ValueOf(environment, "Hub__DataPath") is { Length: > 0 } path ? HubLines.DataDirOf(GrantPaths.Full(path)) : null;
        if (GrantPaths.Same(registered, dataDir))
            return true;
        var data = Path.Join(dataDir, "data");
        return guard.IsDirectory(Path.Join(dataDir, "bin")) && guard.IsDirectory(data) &&
               new[] { Path.Join(dataDir, InstallLog.FileName), Path.Join(data, "hub.db") }.Any(f => guard.Machine.Files.Stat(f) is { IsDirectory: false });
    }

    /// <summary>Refused even for the registered directory, by its given and its final path (a subst drive, a short name).</summary>
    private static string? Place(GrantGuard guard, string dataDir)
    {
        if (guard.IsLink(dataDir))
            return "is a link";
        if (guard.FinalPath(dataDir) is not { } final)
            return "cannot be opened to read its final path";
        string[] names = [dataDir, final];
        if (names.Any(GrantPaths.IsDriveRoot))
            return "is a drive root";
        return guard.Places.ProtectedAndProfiles().FirstOrDefault(p => names.Any(n => GrantPaths.IsOrContains(n, p))) is { } place
            ? $"is or contains {place}"
            : null;
    }
}
