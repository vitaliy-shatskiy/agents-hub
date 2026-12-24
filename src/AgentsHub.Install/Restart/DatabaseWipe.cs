using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Settings;

namespace AgentsHub.Install.Restart;

/// <summary>
///     The files a wipe deletes: exactly the registered database and SQLite's sidecar files, only in the service's own
///     <c>&lt;DataDir&gt;\data</c>, no link among them or their directory. Every check runs before anything stops.
/// </summary>
public static class DatabaseWipe
{
    public static readonly IReadOnlyList<string> Suffixes = ["", "-wal", "-shm", "-journal"];

    /// <summary>Null with <paramref name="set" /> filled; else why not, with the set empty.</summary>
    public static string? FileSet(InstallMachine machine, IReadOnlyList<string> environment, string binDir, out IReadOnlyList<string> set)
    {
        ArgumentNullException.ThrowIfNull(machine);
        set = [];
        var dataPath = SettingLines.ValueOf(environment, "Hub__DataPath");
        if (string.IsNullOrEmpty(dataPath))
            return $"service {RegisteredService.Name} has no Hub__DataPath setting: nothing to wipe";
        // only a database file name is wiped
        var name = Path.GetFileName(dataPath);
        if (name.Length <= 3 || !name.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
            return $"Hub__DataPath '{dataPath}' does not end in a .db file name: nothing was changed";
        var dbDir = Path.GetDirectoryName(Path.GetFullPath(dataPath)) ?? "";
        var serviceData = Path.Join(Path.GetDirectoryName(GrantPaths.Full(binDir)), "data");
        if (!GrantPaths.Same(dbDir, serviceData))
            return $"database directory {dbDir} is not the service's data directory {serviceData}: nothing was changed";
        if (machine.Files.Stat(dbDir) is not { IsDirectory: true } dir)
            return $"database directory {dbDir} does not exist: nothing was changed";
        if (dir.IsReparsePoint || machine.Links.Read(dbDir) is not null)
            return $"{dbDir} is a link: nothing was changed";
        List<string> files = [.. Suffixes.Select(s => Path.Join(dbDir, name + s))];
        if (files.FirstOrDefault(f => machine.Files.Stat(f) is { } facts && (facts.IsDirectory || facts.IsReparsePoint)) is { } odd)
            return $"{odd} is not a plain file: nothing was changed";
        set = files;
        return null;
    }
    /// <summary>Any other file beside them stays.</summary>
    public static IReadOnlyList<string> Delete(IFiles files, IReadOnlyList<string> set)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(set);
        List<string> lines = [];
        foreach (var file in set.Where(f => files.Stat(f) is { IsDirectory: false, IsReparsePoint: false }))
        {
            files.Delete(file);
            lines.Add($"deleted {file}");
        }

        return lines;
    }
}
