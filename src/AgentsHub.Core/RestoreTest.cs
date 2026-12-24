using System.Globalization;
using System.Text.Json;
using AgentsHub.Scheduling;
using AgentsHub.Storage;

namespace AgentsHub.Core;

/// <summary>
///     One restore test. <paramref name="Copy" /> is the tested copy's file name (none when skipped);
///     <paramref name="Reason" /> what
///     it found: the problems of a failed test (tables, ids, counts, never row content), why one was skipped, the task
///     count of a passed one;
///     <paramref name="LastOkAt" /> the last passed test, this one or an earlier one.
/// </summary>
public sealed record RestoreTestResult(
    DateTimeOffset At,
    string Outcome,
    string? Copy,
    string? Reason,
    DateTimeOffset? LastOkAt)
{
    public const string OutcomeOk = "ok";
    public const string OutcomeFailed = "failed";

    /// <summary>No verified copy yet, or backups off: not a failure.</summary>
    public const string OutcomeSkipped = "skipped";
}

/// <summary>
///     The restore test of the backups (D14): the newest verified copy is copied into a temp directory beside the
///     database, migrated, verified (<see cref="HubBackup" />) and read; then the temp files are removed. The live
///     database is never opened. The result is kept in <see cref="StateFile" />. Runs are serialised.
/// </summary>
public sealed partial class RestoreTest : IDisposable
{
    public const string StateFile = "restore-test.json";

    /// <summary>
    ///     The restored file in the temp directory; it and the files SQLite keeps beside it are the only ones a run
    ///     deletes.
    /// </summary>
    public const string RestoredFile = "restore.db";

    /// <summary>A start runs the test when the last passed one is older than this, and the scheduler weekly.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromDays(7);

    private static readonly string[] SqliteSuffixes = ["", "-wal", "-shm", "-journal"];

    private readonly BackupOptions _backup;
    private readonly HubFeatures _features;
    private readonly Func<string, long> _freeSpace;
    private readonly Lock _gate = new();
    private readonly ILogger<RestoreTest> _log;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Lazy<BackupTables> _tables;
    private readonly string _temp;
    private readonly TimeProvider _time;
    private RestoreTestResult? _last;
    private bool _read;

    /// <param name="tempDir">Where a copy is restored; refused when it is the backup directory or inside it.</param>
    /// <param name="features">The modules this hub runs: the restored copy is migrated and checked for them.</param>
    /// <param name="freeSpace">
    ///     The free bytes on the volume of a path; default: the drive of the path (a path with no drive is
    ///     never short).
    /// </param>
    public RestoreTest(BackupOptions backup, string tempDir, HubFeatures features, TimeProvider time,
        ILogger<RestoreTest> log,
        Func<string, long>? freeSpace = null)
    {
        ArgumentNullException.ThrowIfNull(backup);
        ArgumentException.ThrowIfNullOrWhiteSpace(tempDir);
        _temp = Path.GetFullPath(tempDir);
        if (backup.Dir is { } dir && Inside(_temp, Path.GetFullPath(dir)))
            throw new ArgumentException(
                $"the restore test's temp directory {_temp} is the backup directory or inside it", nameof(tempDir));
        _backup = backup;
        _features = features;
        _time = time;
        _log = log;
        _freeSpace = freeSpace ?? FreeBytes;
        // the models only, read once at the first run: no connection is opened
        _tables = new Lazy<BackupTables>(() => HubModules.BackupTables(features));
    }

    public bool Enabled => _backup.Dir is not null;

    /// <summary>The last result: this process's, else the one kept in the backup directory; null when none.</summary>
    public RestoreTestResult? Last
    {
        get
        {
            lock (_gate)
            {
                if (!_read)
                {
                    _read = true;
                    _last ??= ReadState();
                }

                return _last;
            }
        }
    }

    public void Dispose()
    {
        _one.Dispose();
    }

    /// <summary>True when backups are on and no test passed within <see cref="Every" />.</summary>
    public bool Due()
    {
        return Enabled && (Last?.LastOkAt is not { } ok || _time.GetUtcNow() - ok > Every);
    }

    /// <summary>Tests the newest verified copy now. A failure is logged as an error and returned, never thrown.</summary>
    public async Task<RestoreTestResult> RunAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await RunLockedAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>
    ///     Tests now when <see cref="Due" /> - checked again once the run lock is taken, so a run that finished while this one
    ///     waited is not repeated; null when not due.
    /// </summary>
    public async Task<RestoreTestResult?> RunIfDueAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return Due() ? await RunLockedAsync(ct).ConfigureAwait(false) : null;
        }
        finally
        {
            _one.Release();
        }
    }

    private async Task<RestoreTestResult> RunLockedAsync(CancellationToken ct)
    {
        var at = _time.GetUtcNow();
        var previous = Last;
        var lastOk = previous?.LastOkAt;
        if (_backup.Dir is not { } dir)
        {
            // a run killed half way left its files
            CleanAfter();
            return Keep(
                new RestoreTestResult(at, RestoreTestResult.OutcomeSkipped, null,
                    "backups are off: Hub:BackupDir is not set", lastOk), null);
        }

        BackupCopy? copy = null;
        IReadOnlyList<string> problems;
        long tasks = 0;
        var unreachable = false;
        var started = _time.GetTimestamp();
        try
        {
            // a run killed half way left its files
            Clean();
            if (!Directory.Exists(dir) &&
                (lastOk is not null || previous is { Outcome: not RestoreTestResult.OutcomeSkipped }))
            {
                // the directory existed once (a result was kept in it): gone or unreachable is a failure, not a fresh hub
                problems = [$"backup directory unreachable: {dir}"];
                unreachable = true;
            }
            else
            {
                copy = HubBackup.List(dir).FirstOrDefault(c => c.Verified);
                if (copy is null)
                {
                    LogSkipped(_log, "no verified backup copy yet");
                    return Keep(
                        new RestoreTestResult(at, RestoreTestResult.OutcomeSkipped, null, "no verified backup copy yet",
                            lastOk), dir);
                }

                (problems, tasks) = await CheckAsync(copy.Path, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // a copy SQLite cannot open, a migration that fails on it, a temp directory that cannot be written
            problems = [$"the restore failed: {ex.GetBaseException().Message}"];
        }
        finally
        {
            CleanAfter();
        }

        var name = copy is null ? null : Path.GetFileName(copy.Path);
        if (problems.Count > 0)
        {
            LogFailed(_log, name ?? dir, problems.Count, string.Join("; ", problems));
            return Keep(
                new RestoreTestResult(at, RestoreTestResult.OutcomeFailed, name, string.Join("; ", problems), lastOk),
                unreachable ? null : dir);
        }

        var took = (long)_time.GetElapsedTime(started).TotalMilliseconds;
        LogPassed(_log, name!, tasks, took);
        return Keep(new RestoreTestResult(at, RestoreTestResult.OutcomeOk, name,
                string.Create(CultureInfo.InvariantCulture, $"restored, migrated and verified; {tasks} tasks read"),
                at),
            dir);
    }

    /// <returns>The problems (none when the copy passed) and the restored copy's task count.</returns>
    private async Task<(IReadOnlyList<string> Problems, long Tasks)> CheckAsync(string copy, CancellationToken ct)
    {
        Directory.CreateDirectory(_temp);
        // the copy and the WAL its migration writes
        var need = 2 * new FileInfo(copy).Length;
        var free = _freeSpace(_temp);
        if (free < need)
            return (
            [
                string.Create(CultureInfo.InvariantCulture,
                    $"not enough free space in {_temp}: {free} bytes free, {need} needed")
            ], 0);
        var restored = new HubDbOptions { Path = Path.Combine(_temp, RestoredFile) };
        File.Copy(copy, restored.Path);
        // opened as the hub opens its database at the start: the migrations of its modules, the derived objects checked
        await HubMigration.MigrateAsync(restored, _features, ct).ConfigureAwait(false);
        var tables = _tables.Value;
        var problems = await HubBackup.VerifyCopyAsync(restored, tables.Logged, tables.Required, tables.Mapped, ct)
            .ConfigureAwait(false);
        if (problems.Count > 0)
            return (problems, 0);
        var tasks = await CountTasksAsync(restored, ct).ConfigureAwait(false);
        return tasks > 0 ? ([], tasks) : (["ubt_Task: no tasks in the restored copy"], 0);
    }

    private static long FreeBytes(string path)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // a UNC or unknown volume: not measurable, so not refused
            return long.MaxValue;
        }
    }

    private static Task<long> CountTasksAsync(HubDbOptions restored, CancellationToken ct)
    {
        return new HubReader(restored).ReadAsync(async (c, token) =>
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM ubt_Task";
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false),
                CultureInfo.InvariantCulture);
        }, ct);
    }

    /// <summary>
    ///     Deletes the restored file and the files SQLite keeps beside it, then the temp directory when nothing else is
    ///     in it.
    /// </summary>
    private void Clean()
    {
        if (!Directory.Exists(_temp))
            return;
        // the migration, the verification and the task count left pooled connections on it
        HubDb.Release(new HubDbOptions { Path = Path.Combine(_temp, RestoredFile) });
        foreach (var suffix in SqliteSuffixes)
            File.Delete(Path.Combine(_temp, RestoredFile + suffix));
        if (!Directory.EnumerateFileSystemEntries(_temp).Any())
            Directory.Delete(_temp);
    }

    private void CleanAfter()
    {
        try
        {
            Clean();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the result stands; the next run deletes them first
            LogNotCleaned(_log, ex, _temp);
        }
    }

    private RestoreTestResult Keep(RestoreTestResult result, string? dir)
    {
        lock (_gate)
        {
            // a skip (no copy yet) never hides a failure or a pass that is still the latest news
            if (result.Outcome == RestoreTestResult.OutcomeSkipped &&
                _last is { Outcome: not RestoreTestResult.OutcomeSkipped })
                return result;
            _last = result;
            _read = true;
        }

        if (dir is null)
            return result;
        var file = Path.Combine(dir, StateFile);
        var temp = file + ".tmp";
        try
        {
            // made by the first backup; a skip before it records itself as well
            Directory.CreateDirectory(dir);
            File.WriteAllText(temp, JsonSerializer.Serialize(result));
            File.Move(temp, file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // served from memory until the next run writes it
            LogNotKept(_log, ex, file);
        }

        return result;
    }

    private RestoreTestResult? ReadState()
    {
        if (_backup.Dir is not { } dir)
            return null;
        var file = Path.Combine(dir, StateFile);
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<RestoreTestResult>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // as if no test ran: the next start runs one
            LogNotRead(_log, ex, file);
            return null;
        }
    }

    private static bool Inside(string path, string dir)
    {
        var d = Path.TrimEndingDirectorySeparator(dir);
        var p = Path.TrimEndingDirectorySeparator(path);
        return string.Equals(p, d, StringComparison.OrdinalIgnoreCase)
               || p.StartsWith(d + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "backup restore test passed: {Copy}, {Tasks} tasks, {Milliseconds} ms")]
    static partial void LogPassed(ILogger log, string copy, long tasks, long milliseconds);

    [LoggerMessage(Level = LogLevel.Error,
        Message =
            "backup restore test FAILED on {Copy}: {Count} problems: {Problems}; the next weekly run tries again")]
    static partial void LogFailed(ILogger log, string copy, int count, string problems);

    [LoggerMessage(Level = LogLevel.Information, Message = "backup restore test skipped: {Reason}")]
    static partial void LogSkipped(ILogger log, string reason);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "backup restore test: its temp files in {Dir} were not removed; the next run removes them")]
    static partial void LogNotCleaned(ILogger log, Exception ex, string dir);

    [LoggerMessage(Level = LogLevel.Error, Message = "backup restore test: its result could not be written to {File}")]
    static partial void LogNotKept(ILogger log, Exception ex, string file);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "backup restore test: {File} could not be read; taken as no test run")]
    static partial void LogNotRead(ILogger log, Exception ex, string file);
}

/// <summary>
///     The <c>restore-test</c> job: <see cref="RestoreTest.RunAsync" />; a failed test is a failed run, a skipped one
///     is not.
/// </summary>
public sealed class RestoreTestJob(RestoreTest test) : IJobRunner
{
    public const string JobKind = "restore-test";

    /// <summary>Weekly, Sunday 04:15 in the machine's time zone.</summary>
    public static JobSeed Seed { get; } = new(JobKind, JobKind, "0 15 4 ? * SUN");

    public string Kind => JobKind;

    public async Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        var r = await test.RunAsync(ct).ConfigureAwait(false);
        return new JobOutcome(r.Outcome != RestoreTestResult.OutcomeFailed,
            $"{r.Outcome}: {r.Copy ?? "no copy"}: {r.Reason}");
    }
}

/// <summary>The missed weekly run (the PC was off): after <see cref="StartDelay" />, runs when none passed within <see cref="RestoreTest.Every" />.</summary>
public sealed class RestoreTestStart(RestoreTest test, TimeProvider time) : IHostedLifecycleService, IDisposable
{
    internal static readonly TimeSpan StartDelay = BackupService.StartDelay + TimeSpan.FromMinutes(3);

    private readonly CancellationTokenSource _stopping = new();

    /// <summary>The start's check: completed once it ran or the hub stopped.</summary>
    internal Task CatchUp { get; private set; } = Task.CompletedTask;

    public void Dispose()
    {
        _stopping.Dispose();
    }

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        CatchUp = CatchUpAsync(_stopping.Token);
        return Task.CompletedTask;
    }

    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        await CatchUp.ConfigureAwait(false);
    }

    public Task StartingAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StoppedAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    private async Task CatchUpAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(StartDelay, time, ct).ConfigureAwait(false);
            await test.RunIfDueAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }
}