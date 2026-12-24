using AgentsHub.Storage;

namespace AgentsHub.TestSupport;

/// <summary>
///     Deletes a temp tree that holds hub databases: <see cref="HubDb" /> pools its connections, so a database a test
///     opened stays
///     open until its pool is released.
/// </summary>
public static class HubDbFiles
{
    public static void DeleteTree(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Directory.Exists(path))
            foreach (var db in TempDirs.Entries(path).OfType<FileInfo>()
                         .Where(f => f.Extension.Equals(".db", StringComparison.OrdinalIgnoreCase)))
                HubDb.Release(new HubDbOptions { Path = db.FullName });
        TempDirs.DeleteTree(path);
    }
}