using AgentsHub.Scheduling.Persistence;

namespace AgentsHub.Scheduling.Tests;

// The scheduler runs on Quartz's default, the system clock: the cron and catch-up tests wait real (sub-)seconds and are tagged integration
public sealed class HubJobsTests : IAsyncDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly Runner _checks = new("run-checks");
    private readonly Runner _index = new("index");
    private TempHubDb _db = null!;
    private HubJobs _jobs = null!;

    public async ValueTask DisposeAsync()
    {
        if (_jobs is not null)
            await _jobs.DisposeAsync();
        if (_db is not null)
            await _db.DisposeAsync();
    }

    private async Task StartAsync(HubJobsOptions? options = null)
    {
        _db = await TempHubDb.CreateAsync([
            HubContextSpec.For<SchedulingDbContext>(o => new SchedulingDbContext(o), true)
        ]);
        _jobs = new HubJobs(_db.Writer, _db.Reader, [_index, _checks], TimeProvider.System, options);
    }

    private Task SetAsync(string sql)
    {
        return _db.Writer.WriteAsync(ChangeContext.Owner, async (s, ct) =>
        {
            using var cmd = s.Connection.CreateCommand();
            cmd.Transaction = s.Transaction;
            cmd.CommandText = sql;
            return await cmd.ExecuteNonQueryAsync(ct);
        }, None);
    }

    /// <summary>Waits for the scheduled run's record: written after the runner returns, a write no signal reports.</summary>
    private Task RecordedAsync(string name)
    {
        return Poll.UntilAsync(async () => (await _jobs.ListAsync(None)).Single(j => string.Equals(j.Name, name, StringComparison.Ordinal)).LastOutcome is not null,
            $"the recorded outcome of job {name}", TestTimeouts.Hang, None);
    }

    private async Task NothingFiresBefore2099Async()
    {
        var slot = HubJobs.Next("0 0 0 1 1 ? 2099", DateTimeOffset.UtcNow);
        Assert.All(await _jobs.NextFireTimesAsync(None),
            next => Assert.True(next is null || next >= slot, $"a trigger fires at {next:O}, before {slot:O}"));
    }

    [Fact]
    public async Task Upsert_UnknownKind_Refused()
    {
        await StartAsync();
        var ex = await Assert.ThrowsAsync<RefusedException>(() =>
            _jobs.UpsertAsync("x", "rm-rf", "0 0 * * * ?", null, ChangeContext.Owner, None));
        Assert.Contains("index, run-checks", ex.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<RefusedException>(() =>
            _jobs.UpsertAsync("Bad Name", "index", "0 0 * * * ?", null, ChangeContext.Owner, None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("every hour")]
    [InlineData("0 0 * * *")]
    [InlineData("0 61 * * * ?")]
    public async Task BadCron_Refused(string cron)
    {
        await StartAsync();
        await Assert.ThrowsAsync<RefusedException>(() =>
            _jobs.UpsertAsync("x", "index", cron, null, ChangeContext.Owner, None));
        Assert.Empty(await _jobs.ListAsync(None));
    }

    [Fact]
    public async Task Upsert_NameOfAnotherKind_Refused_SameKindUpdates()
    {
        await StartAsync();
        await _jobs.UpsertAsync("nightly", "index", "0 0 3 * * ?", null, ChangeContext.Owner, None);
        await Assert.ThrowsAsync<RefusedException>(() =>
            _jobs.UpsertAsync("nightly", "run-checks", "0 0 3 * * ?", null, ChangeContext.Owner, None));
        var updated = await _jobs.UpsertAsync("nightly", "index", "0 0 4 * * ?", "{}", ChangeContext.Owner, None);
        Assert.Equal("0 0 4 * * ?", updated.Cron);
        Assert.Equal(4, TimeZoneInfo.ConvertTime(updated.NextFireAt!.Value, TimeZoneInfo.Local).Hour);
        Assert.Single(await _jobs.ListAsync(None));
    }

    [Fact]
    public async Task RunNow_RecordsOutcome()
    {
        await StartAsync();
        await _jobs.UpsertAsync("index", "index", "0 0 3 * * ?", "{\"roots\":[]}", ChangeContext.Owner, None);
        Assert.True((await _jobs.RunNowAsync("index", ChangeContext.Owner, None)).Ok);
        Assert.Equal("{\"roots\":[]}", _index.LastArgs);
        var ok = Assert.Single(await _jobs.ListAsync(None));
        Assert.Equal("ok", ok.LastOutcome);
        Assert.NotNull(ok.LastRunAt);

        _index.Next = new JobOutcome(false, "root missing");
        await _jobs.RunNowAsync("index", ChangeContext.Owner, None);
        Assert.Equal("failed: root missing", Assert.Single(await _jobs.ListAsync(None)).LastOutcome);

        _index.Throw = new InvalidOperationException("boom");
        Assert.False((await _jobs.RunNowAsync("index", ChangeContext.Owner, None)).Ok);
        Assert.Equal("failed: boom", Assert.Single(await _jobs.ListAsync(None)).LastOutcome);
        await Assert.ThrowsAsync<NotFoundException>(() => _jobs.RunNowAsync("nope", ChangeContext.Owner, None));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task MissedJob_FiresOnceAtStart()
    {
        await StartAsync(new HubJobsOptions(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(300)));
        await _jobs.UpsertAsync("index", "index", "0 0 0 1 1 ? 2099", null, ChangeContext.Owner, None);
        await _jobs.UpsertAsync("run-checks", "run-checks", "0 0 0 1 1 ? 2099", null, ChangeContext.Owner, None);
        await SetAsync("UPDATE sched_Job SET NextFireAt = 1000 WHERE Name = 'index'");
        await _jobs.StartAsync(None);
        await _index.WaitForRunsAsync(1);
        await RecordedAsync("index");
        await NothingFiresBefore2099Async();
        Assert.Equal(1, _index.Runs);
        Assert.Equal(0, _checks.Runs);
        var row = (await _jobs.ListAsync(None)).Single(j => string.Equals(j.Name, "index", StringComparison.Ordinal));
        Assert.Equal("ok", row.LastOutcome);
        Assert.True(row.NextFireAt > DateTimeOffset.UtcNow);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Cron_FiresOnSchedule()
    {
        await StartAsync();
        await _jobs.UpsertAsync("index", "index", "* * * * * ?", null, ChangeContext.Owner, None);
        await _jobs.StartAsync(None);
        await _index.WaitForRunsAsync(2);
        Assert.True(_index.Runs >= 2);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Stop_CancelsTheRunningJob_AndWaitsForIt()
    {
        await StartAsync();
        _index.Delay = Timeout.InfiniteTimeSpan;
        await _jobs.UpsertAsync("index", "index", "* * * * * ?", null, ChangeContext.Owner, None);
        await _jobs.StartAsync(None);
        await _index.WaitForRunsAsync(1);
        await _jobs.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
        Assert.Equal(1, _index.Finished);
    }

    [Fact]
    public async Task DisabledJob_NeverScheduled()
    {
        await StartAsync();
        await _jobs.UpsertAsync("index", "index", "* * * * * ?", null, ChangeContext.Owner, None);
        await SetAsync("UPDATE sched_Job SET Enabled = 0, NextFireAt = 1000");
        await _jobs.StartAsync(None);
        Assert.Empty(await _jobs.NextFireTimesAsync(None));
        Assert.Equal(0, _index.Runs);
    }

    [Fact]
    public async Task Seed_UpsertsDefaults_KeepsDisabled()
    {
        await StartAsync();
        var first = await _jobs.SeedAsync(HubJobs.DefaultSeeds, ChangeContext.Hub, None);
        Assert.Equal(["index", "run-checks"], first.Upserted);
        Assert.Equal(["embed", "atlas-refresh"], first.Skipped);
        await SetAsync("UPDATE sched_Job SET Enabled = 0 WHERE Name = 'run-checks'");
        var again = await _jobs.SeedAsync(
            [.. HubJobs.DefaultSeeds.Select(s => string.Equals(s.Name, "run-checks", StringComparison.Ordinal) ? s with { Cron = "0 40 * * * ?" } : s)],
            ChangeContext.Hub, None);
        Assert.Equal(["index"], again.Upserted);
        Assert.Equal(["run-checks"], again.KeptDisabled);
        var checks = (await _jobs.ListAsync(None)).Single(j => string.Equals(j.Name, "run-checks", StringComparison.Ordinal));
        Assert.Equal((false, "0 40 * * * ?", (DateTimeOffset?)null), (checks.Enabled, checks.Cron, checks.NextFireAt));
    }

    [Fact]
    public async Task IsRunning_OnlyBetweenStartAndStop()
    {
        await StartAsync();
        await _jobs.UpsertAsync("index", "index", "0 0 3 * * ?", null, ChangeContext.Owner, None);
        await _jobs.RunNowAsync("index", ChangeContext.Owner, None);
        Assert.False(_jobs.IsRunning);
        await _jobs.StartAsync(None);
        Assert.True(_jobs.IsRunning);
        await _jobs.DisposeAsync();
        Assert.False(_jobs.IsRunning);
        await _jobs.StartAsync(None);
        Assert.True(_jobs.IsRunning);
    }

    [Fact]
    public async Task EveryDefinitionChange_Logged()
    {
        await StartAsync();
        await _jobs.UpsertAsync("index", "index", "0 0 3 * * ?", null, ChangeContext.Owner, None);
        await _jobs.RunNowAsync("index", ChangeContext.Owner, None);
        var rows = await _db.LogAsync();
        Assert.Equal([("job", "create"), ("job", "update")], rows.Select(r => (r.Entity, r.Op)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Seed_ThenStart_MissedJobStillFiresOnce()
    {
        await StartAsync(new HubJobsOptions(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(300)));
        await _jobs.SeedAsync([new JobSeed("index", "index", "0 0 0 1 1 ? 2099")], ChangeContext.Hub, None);
        await SetAsync("UPDATE sched_Job SET NextFireAt = 1000");
        var rows = (await _db.LogAsync()).Count;
        // the start seeds the same definition again: no write, and the stored past fire time keeps its catch-up
        await _jobs.StartAsync([new JobSeed("index", "index", "0 0 0 1 1 ? 2099")], None);
        await _index.WaitForRunsAsync(1);
        await RecordedAsync("index");
        await NothingFiresBefore2099Async();
        Assert.Equal(1, _index.Runs);
        Assert.Equal(rows + 1, (await _db.LogAsync()).Count);
    }

    [Fact]
    public async Task Upsert_Unchanged_WritesNothing()
    {
        await StartAsync();
        await _jobs.UpsertAsync("index", "index", "0 0 3 * * ?", null, ChangeContext.Owner, None);
        var rows = (await _db.LogAsync()).Count;
        await _jobs.UpsertAsync("index", "index", "0 0 3 * * ?", null, ChangeContext.Owner, None);
        Assert.Equal(rows, (await _db.LogAsync()).Count);
    }

    [Theory]
    [InlineData("0 0 0 1 1 ? 2020")]
    public async Task NeverFiringCron_Refused(string cron)
    {
        await StartAsync();
        var ex = await Assert.ThrowsAsync<RefusedException>(() =>
            _jobs.UpsertAsync("x", "index", cron, null, ChangeContext.Owner, None));
        Assert.Contains("never fires", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NameWithATrailingNewline_Refused()
    {
        await StartAsync();
        await Assert.ThrowsAsync<RefusedException>(() =>
            _jobs.UpsertAsync("index\n", "index", "0 0 3 * * ?", null, ChangeContext.Owner, None));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task StoredJobWithoutARunner_SkippedAtStart_OthersStillRun()
    {
        await StartAsync();
        await _jobs.UpsertAsync("index", "index", "* * * * * ?", null, ChangeContext.Owner, None);
        await SetAsync(
            "INSERT INTO sched_Job (Name, Kind, Cron, Enabled, Revision) VALUES ('gone', 'removed-kind', '* * * * * ?', 1, 1)");
        await _jobs.StartAsync(None);
        await _index.WaitForRunsAsync(1);
        Assert.StartsWith("failed: no runner", (await _jobs.ListAsync(None)).Single(j => string.Equals(j.Name, "gone", StringComparison.Ordinal)).LastOutcome,
            StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RunsOfOneJob_NeverOverlap()
    {
        await StartAsync();
        await _jobs.UpsertAsync("index", "index", "0 0 3 * * ?", null, ChangeContext.Owner, None);
        _index.Delay = TimeSpan.FromMilliseconds(200);
        await Task.WhenAll(_jobs.RunNowAsync("index", ChangeContext.Owner, None),
            _jobs.RunNowAsync("index", ChangeContext.Owner, None),
            _jobs.RunNowAsync("index", ChangeContext.Owner, None));
        Assert.Equal((3, 1), (_index.Runs, _index.MaxInside));
    }

    [Fact]
    public void BadStaggerWindow_Refused()
    {
        Assert.Throws<ArgumentException>(() => new HubJobs(null!, null!, [], TimeProvider.System,
            new HubJobsOptions(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5))));
    }

    private sealed class Runner(string kind) : IJobRunner
    {
        private readonly Lock _gate = new();
        private readonly List<(int Runs, TaskCompletionSource Reached)> _waits = [];
        private int _finished;
        private int _inside;
        private int _runs;
        public int MaxInside { get; private set; }
        public TimeSpan Delay { get; set; }
        public int Runs => Volatile.Read(ref _runs);
        public int Finished => Volatile.Read(ref _finished);
        public JobOutcome Next { get; set; } = new(true, "fine");
        public Exception? Throw { get; set; }

        public string? LastArgs { get; private set; }
        public string Kind => kind;

        public async Task WaitForRunsAsync(int runs)
        {
            TaskCompletionSource reached;
            lock (_gate)
            {
                if (_runs >= runs)
                    return;
                reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waits.Add((runs, reached));
            }

            try
            {
                await reached.Task.WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
            }
            catch (TimeoutException ex)
            {
                throw new TimeoutException($"waited 10 s for {runs} runs of {kind}, saw {Runs}", ex);
            }
        }

        public async Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct)
        {
            lock (_gate)
            {
                _runs++;
                foreach (var wait in _waits.Where(w => w.Runs <= _runs))
                    wait.Reached.TrySetResult();
            }

            var inside = Interlocked.Increment(ref _inside);
            MaxInside = Math.Max(MaxInside, inside);
            LastArgs = argsJson;
            try
            {
                if (Delay != TimeSpan.Zero)
                    await Task.Delay(Delay, ct);
                return Throw is { } ex ? throw ex : Next;
            }
            finally
            {
                Interlocked.Decrement(ref _inside);
                Interlocked.Increment(ref _finished);
            }
        }
    }
}