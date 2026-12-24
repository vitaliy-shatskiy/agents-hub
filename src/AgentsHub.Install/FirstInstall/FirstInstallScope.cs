using AgentsHub.Install.Grants;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     What a first install may change, taken from the configuration and never from the journal (default deny): the
///     account with its rights, the service, its event source and the configured directories.
/// </summary>
public sealed record FirstInstallScope(string Account, IReadOnlyList<string> Directories)
{
    public static FirstInstallScope Of(ResolvedOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> dirs = [options.DataDir, options.BackupDir, options.QueueDir, options.HookJournalDir];
        if (options.EcoFlagPath.Length > 0 && Path.GetDirectoryName(options.EcoFlagPath) is { Length: > 0 } eco)
            dirs.Add(eco);
        return new FirstInstallScope(options.Account, dirs);
    }

    /// <summary>Null when the path is this run's to change; else why not.</summary>
    public string? PathRefusal(string path, GrantPlaces places)
    {
        ArgumentNullException.ThrowIfNull(places);
        if (GrantPaths.FormRefusal(path) is { } form)
            return form;
        if (GrantPaths.IsDriveRoot(GrantPaths.Full(path)))
            return "a drive root";
        if (places.ProtectedAndProfiles().FirstOrDefault(p => GrantPaths.IsOrContains(path, p)) is { } place)
            return $"at or above the protected {place}";
        // inside a configured directory, or above one: the outermost of the directories the run made on its way
        return Directories.Any(d => GrantPaths.Overlap(d, path)) ? null : "outside the configured directories";
    }
}
