using System.Text.Json;
using AgentsHub.Core;
using AgentsHub.Core.Graphql;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Quartz;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The weekly restore test of the newest backup copy: restored, migrated and verified as at start.</summary>
public sealed class RestoreTestTests(RestoreTestCopies copies) : IClassFixture<RestoreTestCopies>, IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 10, 15, 3, 0, 0, TimeSpan.Zero);
    private readonly ListLogger<RestoreTest> _log = new();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));
    private readonly CountingClock _time = new(Start);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Backups => Path.Combine(_root, "backup");
    private string Temp => Path.Combine(_root, "data", "restore-test");
    private string LiveDb => Path.Combine(_root, "data", "hub.db");

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private RestoreTest Test(string? backups = null, Func<string, long>? freeSpace = null)
    {
        return new RestoreTest(new BackupOptions(backups ?? Backups, TimeSpan.FromHours(24)), Temp, HubFeatures.None,
            _time, _log,
            freeSpace);
    }

    private async Task<RestoreTestResult> RunOnceAsync()
    {
        using var test = Test();
        return await test.RunAsync(Ct);
    }

    private RestoreTestResult? Kept()
    {
        using var test = Test();
        return test.Last;
    }

    /// <summary>As the verified copy made at <paramref name="at" />.</summary>
    private string Place(string source, DateTimeOffset at)
    {
        Directory.CreateDirectory(Backups);
        var path = Path.Combine(Backups, HubBackup.FileName(at));
        File.Copy(source, path);
        return path;
    }

    [Fact]
    public async Task Run_VerifiedCopy_Ok_TempRemoved_KeptInTheBackupDirectory()
    {
        var copy = Place(copies.WithTasks, Start - TimeSpan.FromHours(3));

        var result = await RunOnceAsync();

        Assert.Equal((RestoreTestResult.OutcomeOk, Path.GetFileName(copy), Start, Start),
            (result.Outcome, result.Copy, result.At, result.LastOkAt));
        Assert.Contains("3 tasks", result.Reason, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Temp), "the temp directory is removed");
        Assert.True(File.Exists(Path.Combine(Backups, RestoreTest.StateFile)));
        // the copy itself is never changed
        Assert.Equal(await File.ReadAllBytesAsync(copies.WithTasks, Ct), await File.ReadAllBytesAsync(copy, Ct));
        // a restarted hub reads the result back from the backup directory
        Assert.Equal(result, Kept());
        Assert.DoesNotContain(_log.Entries, e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task Run_TestsTheNewestVerifiedCopy()
    {
        Place(copies.NoTasks, Start - TimeSpan.FromDays(2));
        var newest = Place(copies.WithTasks, Start - TimeSpan.FromDays(1));
        await File.WriteAllBytesAsync(Path.Combine(Backups, HubBackup.FileName(Start - TimeSpan.FromHours(1)) + ".bad"),
            [1, 2, 3], Ct);

        var result = await RunOnceAsync();

        Assert.Equal((RestoreTestResult.OutcomeOk, Path.GetFileName(newest)), (result.Outcome, result.Copy));
    }

    [Fact]
    public async Task Run_NoCopyYet_Skipped_Recorded_NotFailed()
    {
        using var test = Test();

        var result = await test.RunAsync(Ct);

        Assert.Equal((RestoreTestResult.OutcomeSkipped, null, null), (result.Outcome, result.Copy, result.LastOkAt));
        Assert.Contains("no verified backup copy", result.Reason, StringComparison.Ordinal);
        Assert.Equal(result, Kept());
        Assert.DoesNotContain(_log.Entries, e => e.Level >= LogLevel.Error);
        // no success yet: the next start runs it again
        Assert.True(test.Due());
    }

    [Fact]
    public async Task Run_CorruptCopy_Failed_LoggedAsError_TempRemoved()
    {
        var copy = Place(copies.WithTasks, Start - TimeSpan.FromHours(1));
        var bytes = await File.ReadAllBytesAsync(copy, Ct);
        // the header and the first pages overwritten: no longer a database
        Array.Fill(bytes, (byte)0x5A, 0, Math.Min(bytes.Length, 8192));
        await File.WriteAllBytesAsync(copy, bytes, Ct);

        var result = await RunOnceAsync();

        Assert.Equal((RestoreTestResult.OutcomeFailed, (DateTimeOffset?)null), (result.Outcome, result.LastOkAt));
        Assert.False(string.IsNullOrEmpty(result.Reason));
        Assert.False(Directory.Exists(Temp), "the temp directory is removed after a failure too");
        var error = Assert.Single(_log.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains(Path.GetFileName(copy), error.Message, StringComparison.Ordinal);
        Assert.Equal(result, Kept());
    }

    [Fact]
    public async Task Run_CopyWithNoTasks_Failed()
    {
        Place(copies.NoTasks, Start - TimeSpan.FromHours(1));

        var result = await RunOnceAsync();

        Assert.Equal(RestoreTestResult.OutcomeFailed, result.Outcome);
        Assert.Contains("ubt_Task", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_FailureAfterASuccess_KeepsTheLastOk()
    {
        var good = Place(copies.WithTasks, Start - TimeSpan.FromDays(1));
        await RunOnceAsync();
        _time.Advance(TimeSpan.FromDays(1));
        Place(copies.NoTasks, _time.GetUtcNow() - TimeSpan.FromHours(1));

        var result = await RunOnceAsync();

        Assert.Equal((RestoreTestResult.OutcomeFailed, (DateTimeOffset?)Start), (result.Outcome, result.LastOkAt));
        Assert.True(File.Exists(good));
    }

    [Fact]
    public async Task Run_TempLeftByAKilledRun_IsCleaned()
    {
        Directory.CreateDirectory(Temp);
        foreach (var name in new[]
                     { RestoreTest.RestoredFile, RestoreTest.RestoredFile + "-wal", RestoreTest.RestoredFile + "-shm" })
            await File.WriteAllBytesAsync(Path.Combine(Temp, name), [9, 9, 9], Ct);
        Place(copies.WithTasks, Start - TimeSpan.FromHours(1));

        var result = await RunOnceAsync();

        Assert.Equal(RestoreTestResult.OutcomeOk, result.Outcome);
        Assert.False(Directory.Exists(Temp));
    }

    [Fact]
    public async Task Run_StrangerInTheTempDirectory_IsLeftAlone()
    {
        Directory.CreateDirectory(Temp);
        var stranger = Path.Combine(Temp, "hub.db");
        await File.WriteAllBytesAsync(stranger, [1], Ct);
        Place(copies.WithTasks, Start - TimeSpan.FromHours(1));

        var result = await RunOnceAsync();

        Assert.Equal(RestoreTestResult.OutcomeOk, result.Outcome);
        Assert.True(File.Exists(stranger));
        Assert.Equal([stranger], Directory.GetFiles(Temp));
    }

    [Fact]
    public async Task Run_LiveDatabaseExclusivelyLocked_StillOk()
    {
        Place(copies.WithTasks, Start - TimeSpan.FromHours(1));
        Directory.CreateDirectory(Path.GetDirectoryName(LiveDb)!);
        File.Copy(copies.WithTasks, LiveDb);
        using var live =
            new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = LiveDb, Pooling = false }.ToString());
        await live.OpenAsync(Ct);
        using (var lockIt = live.CreateCommand())
        {
            // the copy is in rollback-journal mode: an exclusive lock keeps every reader out
            lockIt.CommandText = "PRAGMA locking_mode=EXCLUSIVE; BEGIN EXCLUSIVE; UPDATE ubt_Task SET Title = Title;";
            await lockIt.ExecuteNonQueryAsync(Ct);
        }

        // the positive control: another connection cannot read the live file now
        using (var probe = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = LiveDb, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString()))
        {
            await probe.OpenAsync(Ct);
            using var read = probe.CreateCommand();
            read.CommandText = "SELECT count(*) FROM ubt_Task";
            read.CommandTimeout = 1;
            Assert.Throws<SqliteException>(() => read.ExecuteScalar());
        }

        var result = await RunOnceAsync();

        Assert.Equal(RestoreTestResult.OutcomeOk, result.Outcome);
        using var commit = live.CreateCommand();
        commit.CommandText = "COMMIT";
        await commit.ExecuteNonQueryAsync(Ct);
    }

    [Fact]
    public async Task Run_BackupDirectoryGoneAfterAFailedRun_StaysFailed()
    {
        Place(copies.NoTasks, Start - TimeSpan.FromHours(1));
        using var test = Test();
        var first = await test.RunAsync(Ct);
        TempDirs.DeleteTree(Backups);

        var second = await test.RunAsync(Ct);

        Assert.Equal((RestoreTestResult.OutcomeFailed, RestoreTestResult.OutcomeFailed),
            (first.Outcome, second.Outcome));
        Assert.Contains("unreachable", second.Reason, StringComparison.Ordinal);
        Assert.Equal(RestoreTestResult.OutcomeFailed, test.Last!.Outcome);
        Assert.Contains(_log.Entries,
            e => e.Level == LogLevel.Error && e.Message.Contains("unreachable", StringComparison.Ordinal));
        // the unreachable directory is not made again by the restore test
        Assert.False(Directory.Exists(Backups));
    }

    [Fact]
    public async Task Run_BackupDirectoryGoneAfterAPass_FailedWithTheLastOkKept()
    {
        Place(copies.WithTasks, Start - TimeSpan.FromHours(1));
        using var test = Test();
        await test.RunAsync(Ct);
        TempDirs.DeleteTree(Backups);
        _time.Advance(TimeSpan.FromDays(1));

        var result = await test.RunAsync(Ct);

        Assert.Equal((RestoreTestResult.OutcomeFailed, (DateTimeOffset?)Start), (result.Outcome, result.LastOkAt));
        Assert.Equal(result, test.Last);
    }

    [Fact]
    public async Task Run_NoCopyLeftAfterAFailedRun_SkipDoesNotReplaceTheFailure()
    {
        var copy = Place(copies.NoTasks, Start - TimeSpan.FromHours(1));
        using var test = Test();
        var failed = await test.RunAsync(Ct);
        File.Delete(copy);

        var skipped = await test.RunAsync(Ct);

        Assert.Equal(RestoreTestResult.OutcomeSkipped, skipped.Outcome);
        Assert.Equal(failed, test.Last);
        Assert.Equal(failed, Kept());
    }

    [Fact]
    public async Task Run_EmptyBackupDirectory_StillSkipped()
    {
        Directory.CreateDirectory(Backups);

        var result = await RunOnceAsync();

        Assert.Equal(RestoreTestResult.OutcomeSkipped, result.Outcome);
        Assert.Equal(result, Kept());
    }

    [Fact]
    public async Task RunIfDue_ConcurrentWithARun_RunsOnlyOnce()
    {
        Place(copies.WithTasks, Start - TimeSpan.FromHours(1));
        using var test = Test();
        Assert.True(test.Due());

        var weekly = test.RunAsync(Ct);
        var catchUp = test.RunIfDueAsync(Ct);
        var runs = (await weekly, await catchUp);

        Assert.Equal(RestoreTestResult.OutcomeOk, runs.Item1.Outcome);
        Assert.Null(runs.Item2);
        Assert.Equal(1, _log.Entries.Count(e => e.Message.Contains("restore test passed", StringComparison.Ordinal)));
        Assert.Null(await test.RunIfDueAsync(Ct));
    }

    [Fact]
    public async Task Run_BackupsOff_CleansTheLeftovers()
    {
        Directory.CreateDirectory(Temp);
        await File.WriteAllBytesAsync(Path.Combine(Temp, RestoreTest.RestoredFile), [9, 9, 9], Ct);
        using var test = new RestoreTest(new BackupOptions(null, TimeSpan.FromHours(24)), Temp, HubFeatures.None, _time,
            _log);

        var result = await test.RunAsync(Ct);

        Assert.Equal(RestoreTestResult.OutcomeSkipped, result.Outcome);
        Assert.False(Directory.Exists(Temp));
    }

    [Fact]
    public async Task Run_NotEnoughFreeSpace_Failed_NothingCopied()
    {
        var copy = Place(copies.WithTasks, Start - TimeSpan.FromHours(1));
        var size = new FileInfo(copy).Length;
        var probed = new List<string>();
        using var test = Test(freeSpace: p =>
        {
            probed.Add(p);
            return 2 * size - 1;
        });

        var result = await test.RunAsync(Ct);

        Assert.Equal(RestoreTestResult.OutcomeFailed, result.Outcome);
        Assert.Contains("not enough free space", result.Reason, StringComparison.Ordinal);
        Assert.Equal([Temp], probed);
        Assert.False(Directory.Exists(Temp));
    }

    [Fact]
    public async Task Run_ExactlyEnoughFreeSpace_Ok()
    {
        var copy = Place(copies.WithTasks, Start - TimeSpan.FromHours(1));
        var size = new FileInfo(copy).Length;
        using var test = Test(freeSpace: _ => 2 * size);

        var result = await test.RunAsync(Ct);

        Assert.Equal(RestoreTestResult.OutcomeOk, result.Outcome);
    }

    [Fact]
    public void Ctor_TempInTheBackupDirectory_Refused()
    {
        Assert.Throws<ArgumentException>(() => new RestoreTest(new BackupOptions(Backups, TimeSpan.FromHours(24)),
            Backups, HubFeatures.None, _time, _log));
        Assert.Throws<ArgumentException>(() =>
            new RestoreTest(new BackupOptions(Backups, TimeSpan.FromHours(24)), Path.Combine(Backups, "t"),
                HubFeatures.None, _time, _log));
    }

    [Fact]
    public async Task Run_BackupsOff_Skipped()
    {
        using var test = new RestoreTest(new BackupOptions(null, TimeSpan.FromHours(24)), Temp, HubFeatures.None, _time,
            _log);

        var result = await test.RunAsync(Ct);

        Assert.Equal(RestoreTestResult.OutcomeSkipped, result.Outcome);
        Assert.False(test.Due());
        Assert.False(Directory.Exists(_root));
    }

    [Theory]
    [InlineData(6, false)]
    [InlineData(8, true)]
    public async Task Start_RunsOnlyWhenTheLastSuccessIsOlderThanAWeek(int daysAgo, bool runs)
    {
        Place(copies.WithTasks, Start - TimeSpan.FromDays(10));
        var before = new RestoreTestResult(Start - TimeSpan.FromDays(daysAgo), RestoreTestResult.OutcomeOk, "hub-x.db",
            "restored",
            Start - TimeSpan.FromDays(daysAgo));
        await File.WriteAllTextAsync(Path.Combine(Backups, RestoreTest.StateFile), JsonSerializer.Serialize(before),
            Ct);
        using var test = Test();
        using var start = new RestoreTestStart(test, _time);
        await start.StartedAsync(Ct);

        _time.Advance(RestoreTestStart.StartDelay - TimeSpan.FromSeconds(1));
        // the start delay, armed by StartedAsync, is the catch-up's only wake-up: it did not fire
        Assert.Equal(0, _time.Fired);
        Assert.False(start.CatchUp.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(1));
        await start.CatchUp.WaitAsync(TestTimeouts.Hang, Ct);
        await start.StoppingAsync(Ct);

        // a run is recorded as passed at the time it ran
        var at = Start + RestoreTestStart.StartDelay;
        Assert.Equal(runs ? (at, at) : (before.At, before.LastOkAt), (test.Last!.At, test.Last.LastOkAt));
    }

    [Fact]
    public async Task Start_StopBeforeTheDelay_EndsWithoutARun()
    {
        using var test = Test();
        using var start = new RestoreTestStart(test, _time);
        await start.StartedAsync(Ct);

        await start.StoppingAsync(Ct);

        Assert.True(start.CatchUp.IsCompleted);
        Assert.Null(test.Last);
    }

    [Fact]
    public async Task Job_OutcomeFollowsTheResult()
    {
        using var test = Test();
        var job = new RestoreTestJob(test);
        var skipped = await job.RunAsync(null, Ct);
        Place(copies.NoTasks, Start - TimeSpan.FromHours(1));
        var failed = await job.RunAsync(null, Ct);

        Assert.True(skipped.Ok, skipped.Detail);
        Assert.False(failed.Ok);
        Assert.Contains("ubt_Task", failed.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Seeds_HoldTheWeeklyRestoreTest()
    {
        var seed = Assert.Single(SchedulerService.Seeds(HubFeatures.None, MemoryConfig.None),
            s => string.Equals(s.Kind, RestoreTestJob.JobKind, StringComparison.Ordinal));
        var cron = new CronExpression(seed.Cron) { TimeZone = TimeZoneInfo.Local };
        var first = TimeZoneInfo.ConvertTime(cron.GetNextValidTimeAfter(Start)!.Value, TimeZoneInfo.Local);
        var second = TimeZoneInfo.ConvertTime(cron.GetNextValidTimeAfter(first)!.Value, TimeZoneInfo.Local);

        // a week of local days apart, at the same local time (across a clock change too)
        Assert.Equal((7, first.TimeOfDay), ((second.Date - first.Date).Days, second.TimeOfDay));
    }

    [Fact]
    public void Status_FailedRestoreTest_BackupNotOk_WithTheReason()
    {
        var verified = new BackupStatus(new BackupCopy("hub.db", Start, true), 1, []);
        var failed =
            new RestoreTestResult(Start, RestoreTestResult.OutcomeFailed, "hub.db", "ubt_Task: no tasks", null);
        var skipped = new RestoreTestResult(Start, RestoreTestResult.OutcomeSkipped, null,
            "no verified backup copy yet", null);

        var bad = HubStatusReader.BackupStateOf(verified, failed);
        var fine = HubStatusReader.BackupStateOf(verified, skipped);
        var none = HubStatusReader.BackupStateOf(verified, null);

        Assert.Equal((false, "restore test failed: ubt_Task: no tasks"), (bad.Ok, bad.Error));
        Assert.Equal(new RestoreTestState(Start, RestoreTestResult.OutcomeFailed, "ubt_Task: no tasks", null),
            bad.RestoreTest);
        Assert.Equal((true, null, RestoreTestResult.OutcomeSkipped), (fine.Ok, fine.Error, fine.RestoreTest?.Outcome));
        Assert.Equal((true, null, null), (none.Ok, none.Error, none.RestoreTest));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Wiring_StartCatchUpOnlyWithBackups(bool backups)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LiveDb)!);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Hub:DataPath"] = LiveDb,
            ["Hub:PipeName"] = $"agents-hub-test-{Guid.NewGuid():N}",
            ["Hub:BackupDir"] = backups ? Backups : null
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        Program.AddHubServices(services, config);
        await using var provider = services.BuildServiceProvider();

        Assert.Equal(backups ? 1 : 0, provider.GetServices<IHostedService>().Count(h => h is RestoreTestStart));
        Assert.Equal(backups, provider.GetRequiredService<RestoreTest>().Enabled);
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        private readonly List<(LogLevel Level, string Message)> _entries = [];

        public IReadOnlyList<(LogLevel Level, string Message)> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (_entries)
            {
                _entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }
}
