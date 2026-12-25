using System.Collections.Concurrent;
using AgentsHub.Storage;

namespace AgentsHub.TestSupport;

/// <summary>
/// Migrated database files, one per key and process: a test starts on a copy instead of running every migration again.
/// The files are removed when the process ends.
/// </summary>
public static class DbTemplates
{
    private static readonly ConcurrentDictionary<object, Task<string>> Built = new();
    private static readonly ConcurrentQueue<string> Files = new();

    static DbTemplates()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            foreach (var path in Files)
                DeleteFiles(path);
        };
    }

    /// <summary>The folder of every test database.</summary>
    public static string Folder { get; } =
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "aghub-tests")).FullName;

    /// <summary>
    /// Copies the template of <paramref name="key" /> to <paramref name="path" />; the first call builds it with
    /// <paramref name="build" />, the production migration. A failed or cancelled build is tried again by the next call.
    /// </summary>
    public static async Task CopyToAsync(string path, object key, Func<HubDbOptions, Task> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        // cold until it won the key: callers at the same moment wait for one build
        var start = new Task<Task<string>>(() => BuildAsync(build));
        var mine = start.Unwrap();
        var built = Built.GetOrAdd(key, mine);
        if (ReferenceEquals(built, mine))
            start.Start(TaskScheduler.Default);
        try
        {
            File.Copy(await built, path);
        }
        catch when (!built.IsCompletedSuccessfully)
        {
            Built.TryRemove(new KeyValuePair<object, Task<string>>(key, built));
            throw;
        }
    }

    private static async Task<string> BuildAsync(Func<HubDbOptions, Task> build)
    {
        var options = new HubDbOptions
        { Path = Path.Combine(Folder, $"template-{Environment.ProcessId}-{Guid.NewGuid():N}.db") };
        Files.Enqueue(options.Path);
        await build(options);
        // fold the WAL into the main file so one file copy carries everything; journal_mode=WAL stays in the file header
        await using (var conn = HubDb.Open(options, false))
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            await cmd.ExecuteNonQueryAsync();
        }

        var wal = new FileInfo(options.Path + "-wal");
        if (wal.Exists && wal.Length > 0)
            throw new InvalidOperationException($"template WAL {wal.FullName} not empty after the checkpoint");
        // no pooled connection keeps the template open while tests copy it
        HubDb.Release(options);
        return options.Path;
    }

    private static void DeleteFiles(string path)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            try
            {
                File.Delete(path + suffix);
            }
            catch (IOException ex)
            {
                // process exit: a file still held is left in the temp directory, never a reason to fail the run
                Console.Error.WriteLine($"DbTemplates: {path}{suffix} not deleted: {ex.Message}");
            }
    }
}
