using AgentsHub.Core;
using AgentsHub.Scheduling;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>One requested run at a time, taken also from a process without administrator rights.</summary>
public sealed partial class AtlasRefreshTests : IDisposable
{
    /// <summary>A bound, never a pause.</summary>
    private static readonly TimeSpan Soon = TestTimeouts.Hang;

    private static readonly AtlasRefreshEnded Failed = new(false, 0);
    private readonly string _tmp = Directory.CreateTempSubdirectory("aghub-atlas-refresh-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        TempDirs.DeleteTree(_tmp);
    }

    private static string SaidOf(string reason)
    {
        return "atlas refresh requested by an owner process: " + reason;
    }

    private static async Task RunToItsEndAsync(HeldJobs jobs, AtlasRefreshRequests requests)
    {
        var asked = await requests.RequestAsync(Ct);
        Assert.Equal((true, false), (asked.Queued, asked.Coalesced));
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));
        jobs.Finish();
        Assert.True((await asked.Run!.WaitAsync(Soon, Ct)).Ok);
    }

    private static async Task WaitsItsTurnThenRunsAsync(HeldJobs jobs, DelayClock clock, AtlasRefreshAnswer request)
    {
        Assert.True(await clock.Delaying.WaitAsync(Soon, Ct));
        clock.Advance(AtlasRefreshRequests.MinInterval);
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));
        jobs.Finish();
        Assert.True((await request.Run!.WaitAsync(Soon, Ct)).Ok);
    }

    /// <summary>
    ///     Requests before the run starts join it; requests in flight ask for exactly one trailing run, which starts no
    ///     sooner than the minimum interval after the first ended.
    /// </summary>
    [Fact]
    public async Task Refresh_TwoRequests_OneRun()
    {
        var jobs = new HeldJobs();
        var clock = new DelayClock();
        await using var requests = new AtlasRefreshRequests(jobs, clock);

        var first = await requests.RequestAsync(Ct);
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct)); // the run is in the job now
        clock.Advance(TimeSpan.FromSeconds(1));
        var second = await requests.RequestAsync(Ct);
        clock.Advance(TimeSpan.FromSeconds(1));
        var third = await requests.RequestAsync(Ct);

        Assert.Equal((true, false), (first.Queued, first.Coalesced));
        // in flight: both join one trailing run
        Assert.Equal((false, true, first.SinceUnixMs + 1000), (second.Queued, second.Coalesced, second.SinceUnixMs));
        Assert.Equal((false, true, second.SinceUnixMs), (third.Queued, third.Coalesced, third.SinceUnixMs));
        Assert.Same(second.Run, third.Run);
        Assert.NotSame(first.Run, second.Run);
        jobs.Finish();
        Assert.True((await first.Run!.WaitAsync(Soon, Ct)).Ok);
        Assert.True(await clock.Delaying.WaitAsync(Soon, Ct));
        Assert.Equal((AtlasRefreshRequests.MinInterval, 1), (clock.Due, jobs.RunCount));
        var fourth = await requests.RequestAsync(Ct);
        Assert.Same(second.Run, fourth.Run);
        Assert.False(second.Run!.IsCompleted);
        clock.Advance(AtlasRefreshRequests.MinInterval - TimeSpan.FromSeconds(1));
        Assert.Equal((0, 1), (clock.Fired, jobs.RunCount)); // a second short of the interval: the wait has not ended
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, clock.Fired);
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));
        jobs.Finish();
        await second.Run.WaitAsync(Soon, Ct);
        // four requests, two runs, none left
        Assert.Null(requests.Current);
        Assert.Equal((2, 0, 0), (jobs.RunCount, clock.Delaying.CurrentCount, jobs.Started.CurrentCount));
        var fifth = await requests.RequestAsync(Ct);
        Assert.Equal((true, false), (fifth.Queued, fifth.Coalesced));
        Assert.True(await clock.Delaying.WaitAsync(Soon, Ct));
        Assert.Equal(2, jobs.RunCount); // in its wait: not started
        clock.Advance(AtlasRefreshRequests.MinInterval);
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));
        jobs.Finish();
        await fifth.Run!.WaitAsync(Soon, Ct);
        Assert.Equal(3, jobs.RunCount);
    }

    [Fact]
    public async Task Refresh_JobDisabledOrMissing_NotQueued()
    {
        var jobs = new HeldJobs();
        await using var requests = new AtlasRefreshRequests(jobs, TimeProvider.System);
        jobs.Job = jobs.Job! with { Enabled = false };

        var disabled = await requests.RequestAsync(Ct);
        jobs.Job = null;
        var missing = await requests.RequestAsync(Ct);

        Assert.Equal((false, false, "not queued: the atlas-refresh job is disabled"),
            (disabled.Queued, disabled.Coalesced, disabled.NotQueued));
        Assert.Equal((false, false, "not queued: this hub has no atlas-refresh job"),
            (missing.Queued, missing.Coalesced, missing.NotQueued));
        Assert.Null(disabled.Run);
        Assert.Empty(jobs.Runs);
        Assert.Null(requests.Current);
    }

    /// <summary>The job is read again after the wait: run-now would run a disabled job.</summary>
    [Fact]
    public async Task Refresh_JobDisabledWhileTheRunWaitsForItsTurn_DoesNotRun()
    {
        var jobs = new HeldJobs();
        var clock = new DelayClock();
        await using var requests = new AtlasRefreshRequests(jobs, clock);
        await RunToItsEndAsync(jobs, requests);

        var second = await requests.RequestAsync(Ct); // queued inside the interval: it waits
        Assert.True(second.Queued);
        Assert.True(await clock.Delaying.WaitAsync(Soon, Ct)); // the loop is in its wait
        jobs.Job = jobs.Job! with { Enabled = false };
        clock.Advance(AtlasRefreshRequests.MinInterval);
        var ended = await second.Run!.WaitAsync(Soon, Ct);

        Assert.Equal(new AtlasRefreshEnded(false, 0, "not queued: the atlas-refresh job is disabled"), ended);
        Assert.Equal(1, jobs.RunCount);
        Assert.Null(requests.Current);
    }

    /// <summary>The job is read again before every run, not only after a wait.</summary>
    [Theory]
    [InlineData(true, "not queued: the atlas-refresh job is disabled")]
    [InlineData(false, "not queued: this hub has no atlas-refresh job")]
    public async Task Refresh_JobDisabledOrRemovedRightAfterTheRequest_DoesNotRun(bool disabled, string why)
    {
        var jobs = new HeldJobs();
        jobs.OnList = (n, job) =>
        {
            if (n == 1)
                return job;
            return disabled ? job! with { Enabled = false } : null;
        };
        await using var requests = new AtlasRefreshRequests(jobs, new DelayClock());

        var first = await requests.RequestAsync(Ct); // no run before it: it does not wait
        var ended = await first.Run!.WaitAsync(Soon, Ct);

        Assert.True(first.Queued);
        Assert.Equal(new AtlasRefreshEnded(false, 0, why), ended);
        Assert.Equal(0, jobs.RunCount);
        Assert.Null(requests.Current);
    }

    [Fact]
    public async Task Stop_CancelsTheRunInFlight_AndAwaitsIt()
    {
        var jobs = new HeldJobs
        { Leave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var stopping = new CancellationTokenSource();
        var requests = new AtlasRefreshRequests(jobs, TimeProvider.System, stopping: stopping.Token);
        var run = (await requests.RequestAsync(Ct)).Run!;
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));
        var trailing = (await requests.RequestAsync(Ct)).Run!;

        await stopping.CancelAsync();
        var stop = requests.DisposeAsync().AsTask();
        await jobs.Cancelled.Task.WaitAsync(Soon, Ct); // the run got the hub's stopping token
        // the run is still in its last write: the stop waits for it
        Assert.False(stop.IsCompleted);
        Assert.False(run.IsCompleted);
        jobs.Leave.SetResult();
        await stop.WaitAsync(Soon, Ct);

        Assert.True(jobs.Left); // the stop returned only after the run had left the job
        Assert.Equal(Failed, await run);
        Assert.Equal(Failed, await trailing.WaitAsync(Soon, Ct)); // no trailing run on a hub that stops
        Assert.Equal(1, jobs.RunCount);
        Assert.Null(requests.Current);
    }

    /// <summary>The hub's own stop is the one end that is not said.</summary>
    [Fact]
    public async Task Stop_WhileARunWaitsForItsTurn_EndsItNotRun_TheStopDoesNotThrow()
    {
        var jobs = new HeldJobs();
        var clock = new DelayClock();
        var log = new RecordingLogger();
        using var stopping = new CancellationTokenSource();
        var requests = new AtlasRefreshRequests(jobs, clock, log, stopping: stopping.Token);
        await RunToItsEndAsync(jobs, requests);
        var waiting = await requests.RequestAsync(Ct);
        Assert.True(await clock.Delaying.WaitAsync(Soon, Ct)); // the loop is in its wait

        await stopping.CancelAsync();
        await requests.DisposeAsync();

        Assert.Equal(Failed, await waiting.Run!.WaitAsync(Soon, Ct));
        Assert.Equal((1, 0), (jobs.RunCount, clock.Fired));
        Assert.Null(requests.Current);
        Assert.Empty(log.Said); // the stop awaited the loop: nothing more can be said
    }

    /// <summary>The stop waits <see cref="AtlasRefreshRequests.StopWait" /> by the hub's clock, says so and returns.</summary>
    [Fact]
    public async Task Stop_ARunThatIgnoresItsToken_TheStopWaitsItsTime_SaysSo_AndReturns()
    {
        var jobs = new HeldJobs { IgnoresItsToken = true };
        var clock = new DelayClock();
        var log = new RecordingLogger();
        using var stopping = new CancellationTokenSource();
        var requests = new AtlasRefreshRequests(jobs, clock, log, stopping: stopping.Token);
        var run = (await requests.RequestAsync(Ct)).Run!;
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));
        try
        {
            await stopping.CancelAsync();
            var stop = requests.DisposeAsync().AsTask();

            Assert.True(await clock.Delaying.WaitAsync(Soon, Ct)); // the stop's wait has begun, on the hub's clock
            Assert.Equal(AtlasRefreshRequests.StopWait, clock.Due);
            clock.Advance(AtlasRefreshRequests.StopWait - TimeSpan.FromSeconds(1));
            Assert.Equal((0, false), (clock.Fired, stop.IsCompleted)); // a second short: still waiting
            clock.Advance(TimeSpan.FromSeconds(1));
            await stop.WaitAsync(Soon, Ct);

            Assert.Equal([SaidOf("the run did not end within 15 s of the hub's stop")], log.Said);
            Assert.False(run.IsCompleted); // the run is still in the job
        }
        finally
        {
            jobs.Finish(); // the run that outlived the stop ends
        }

        Assert.True((await run.WaitAsync(Soon, Ct)).Ok);
    }

    /// <summary>
    ///     With a clock that nobody moves, the stop is bounded by the wall clock too
    ///     (<see cref="AtlasRefreshRequests.WallStopWait" />).
    /// </summary>
    [Fact]
    public async Task Stop_AStuckRunOnAClockNobodyMoves_TheStopEndsByTheWallClock()
    {
        var jobs = new HeldJobs { IgnoresItsToken = true };
        var clock = new DelayClock();
        var log = new RecordingLogger();
        using var stopping = new CancellationTokenSource();
        var requests = new AtlasRefreshRequests(jobs, clock, log, stopping: stopping.Token)
        { WallStopWait = TimeSpan.FromMilliseconds(200) };
        var run = (await requests.RequestAsync(Ct)).Run!;
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));
        try
        {
            await stopping.CancelAsync();

            await requests.DisposeAsync().AsTask().WaitAsync(Soon, Ct); // the hub's clock never moves

            Assert.Equal(0, clock.Fired);
            Assert.Equal([SaidOf("the run did not end within 15 s of the hub's stop")], log.Said);
            Assert.False(run.IsCompleted);
        }
        finally
        {
            jobs.Finish();
        }

        Assert.True((await run.WaitAsync(Soon, Ct)).Ok);
    }

    /// <summary>A store failure under a run is the run's failed end, never a fault the hub's stop rethrows.</summary>
    [Fact]
    public async Task Run_TheStoreFails_EndsFailed_TheStopDoesNotThrow()
    {
        var jobs = new HeldJobs { Throws = new DbUpdateException("database is locked") };
        var requests = new AtlasRefreshRequests(jobs, TimeProvider.System);

        var ended = await (await requests.RequestAsync(Ct)).Run!.WaitAsync(Soon, Ct);
        await requests.DisposeAsync();

        Assert.Equal(Failed, ended);
        jobs.Throws = new SqliteException("disk I/O error", 10);
        var again = new AtlasRefreshRequests(jobs, TimeProvider.System);
        Assert.Equal(Failed, await (await again.RequestAsync(Ct)).Run!.WaitAsync(Soon, Ct));
        await again.DisposeAsync();
    }

    /// <summary>Whatever a run throws, of any type, is its failed end; the loop goes on.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_ThrowsATypeNoListNames_EndsFailed_IdleAgain_TheNextRequestRuns_TheStopDoesNotThrow(
        bool conflict)
    {
        var jobs = new HeldJobs
        {
            Throws = conflict
                ? new ConcurrencyConflictException("sched_Job", 1)
                : new TimeoutException("the store did not answer")
        };
        var clock = new DelayClock();
        var requests = new AtlasRefreshRequests(jobs, clock);

        var first = await requests.RequestAsync(Ct);
        Assert.Equal(Failed, await first.Run!.WaitAsync(Soon, Ct));
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));
        Assert.Null(requests.Current); // idle: no slot left "running"

        jobs.Throws = null;
        var second = await requests.RequestAsync(Ct);
        Assert.Equal((true, false),
            (second.Queued, second.Coalesced)); // a run of its own, not a join of a slot that never runs
        await WaitsItsTurnThenRunsAsync(jobs, clock, second);
        Assert.Equal(2, jobs.RunCount);
        await requests.DisposeAsync();
    }

    /// <summary>A logger that throws (disposed with its host) does not stop the loop.</summary>
    [Fact]
    public async Task Run_Faults_TheLoggerThrows_TheTrailingRunStillRuns_TheStopDoesNotThrow()
    {
        var jobs = new HeldJobs();
        var clock = new DelayClock();
        var log = new ThrowingLogger();
        var requests = new AtlasRefreshRequests(jobs, clock, log);
        var first = await requests.RequestAsync(Ct);
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));
        var trailing = await requests.RequestAsync(Ct); // in flight: one trailing run

        jobs.Fail(new TimeoutException("the store did not answer"));

        Assert.Equal(Failed, await first.Run!.WaitAsync(Soon, Ct));
        await WaitsItsTurnThenRunsAsync(jobs, clock, trailing);
        Assert.Null(requests.Current);
        Assert.Equal((1, 1),
            (log.Calls, requests.Unsaid)); // control: the failure did reach the logger, which threw, and was counted
        var third = await requests.RequestAsync(Ct);
        Assert.Equal((true, false), (third.Queued, third.Coalesced));
        Assert.NotSame(trailing.Run, third.Run);
        await WaitsItsTurnThenRunsAsync(jobs, clock, third);
        Assert.Equal(3, jobs.RunCount);
        await requests.DisposeAsync();
    }

    [Fact]
    public async Task Run_EndsNotOk_TheLoggerThrows_TheEndKeepsItsGeneration()
    {
        var jobs = new HeldJobs();
        var log = new ThrowingLogger();
        var generation = 4L;
        var requests = new AtlasRefreshRequests(jobs, new DelayClock(), log,
            _ => Task.FromResult(Volatile.Read(ref generation)));
        var first = await requests.RequestAsync(Ct);
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));

        Volatile.Write(ref generation, 5);
        jobs.Finish(new JobOutcome(false, "git could not read a repository"));

        Assert.Equal(new AtlasRefreshEnded(false, 5), await first.Run!.WaitAsync(Soon, Ct));
        Assert.Equal((1, 1), (log.Calls, requests.Unsaid));
        Assert.Null(requests.Current);
        await requests.DisposeAsync();
    }

    /// <summary>A clock that throws where a run's end is read changes no run's result.</summary>
    [Fact]
    public async Task Clock_ThrowsAtARunsEnd_TheRunKeepsItsResult_ItIsSaid_IdleAgain_TheNextRequestRuns()
    {
        var jobs = new HeldJobs();
        var clock = new DelayClock();
        var log = new RecordingLogger();
        var generation = 4L;
        var requests = new AtlasRefreshRequests(jobs, clock, log, _ => Task.FromResult(Volatile.Read(ref generation)));
        clock.FailRead(2,
            new InvalidOperationException(
                "the clock could not be read")); // the request reads it first, the run's end second
        var first = await requests.RequestAsync(Ct);
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));

        Volatile.Write(ref generation, 5);
        jobs.Finish();

        Assert.Equal(new AtlasRefreshEnded(true, 5), await first.Run!.WaitAsync(Soon, Ct));
        Assert.Equal([SaidOf("InvalidOperationException: the clock could not be read")],
            log.Said); // said before the run's end was given out
        Assert.Null(requests.Current);
        await RunToItsEndAsync(jobs, requests); // no end was read, so there is no interval to wait for
        Assert.Equal(2, jobs.RunCount);
        await requests.DisposeAsync();
    }

    /// <summary>A clock that throws where the loop reads the wait ends that request failed, with no run.</summary>
    [Fact]
    public async Task Clock_ThrowsAtTheWaitForATurn_TheRequestEndsFailed_IdleAgain_TheNextRequestRuns()
    {
        var jobs = new HeldJobs();
        var clock = new DelayClock();
        var requests = new AtlasRefreshRequests(jobs, clock);
        await RunToItsEndAsync(jobs, requests);
        clock.FailRead(2,
            new InvalidOperationException(
                "the clock could not be read")); // the request reads it first, the wait second

        var second = await requests.RequestAsync(Ct);

        Assert.Equal(Failed, await second.Run!.WaitAsync(Soon, Ct));
        Assert.Equal((1, 0), (jobs.RunCount, clock.Delaying.CurrentCount));
        Assert.Null(requests.Current);
        var third = await requests.RequestAsync(Ct);
        Assert.Equal((true, false), (third.Queued, third.Coalesced));
        await WaitsItsTurnThenRunsAsync(jobs, clock, third);
        await requests.DisposeAsync();
    }

    /// <summary>A failed read of the job is that request's failed end, with no run.</summary>
    [Fact]
    public async Task JobList_ThrowsAtTheLoopsRead_TheRequestEndsFailed_IdleAgain_TheNextRequestRuns()
    {
        var jobs = new HeldJobs();
        jobs.OnList = (n, job) => n == 2 ? throw new TimeoutException("the store did not answer") : job;
        var clock = new DelayClock();
        var requests = new AtlasRefreshRequests(jobs, clock);

        var first = await requests.RequestAsync(Ct);

        Assert.Equal(Failed, await first.Run!.WaitAsync(Soon, Ct));
        Assert.Equal(0, jobs.RunCount);
        Assert.Null(requests.Current);
        await RunToItsEndAsync(jobs, requests); // nothing ran, so there is no interval to wait for
        Assert.Equal((1, 0), (jobs.RunCount, clock.Delaying.CurrentCount));
        await requests.DisposeAsync();
    }

    /// <summary>A cancellation that is not the hub's stop is said as any other failure.</summary>
    [Fact]
    public async Task JobList_CancelledNotByTheHubsStop_IsSaid_TheRequestEndsFailed()
    {
        var jobs = new HeldJobs();
        jobs.OnList = (n, job) => n == 2 ? throw new OperationCanceledException("the store cancelled the read") : job;
        var log = new RecordingLogger();
        var requests = new AtlasRefreshRequests(jobs, new DelayClock(), log);

        var first = await requests.RequestAsync(Ct);

        Assert.Equal(Failed, await first.Run!.WaitAsync(Soon, Ct));
        Assert.True(await log.Entry.WaitAsync(Soon, Ct)); // said after the request's end
        Assert.Equal([SaidOf("cancelled, not by the hub's stop")], log.Said);
        Assert.Equal(0, jobs.RunCount);
        Assert.Null(requests.Current);
        await requests.DisposeAsync();
    }

    /// <summary>Only a run sets the interval: after a slot that did not run, the next run starts at once.</summary>
    [Fact]
    public async Task Refresh_ASlotThatDidNotRun_SetsNoIntervalForTheNextRun()
    {
        var jobs = new HeldJobs();
        jobs.OnList = (n, job) => n == 2 ? job! with { Enabled = false } : job;
        var clock = new DelayClock();
        await using var requests = new AtlasRefreshRequests(jobs, clock);
        var first = await requests.RequestAsync(Ct);
        Assert.Equal("not queued: the atlas-refresh job is disabled", (await first.Run!.WaitAsync(Soon, Ct)).NotRun);

        var second = await requests.RequestAsync(Ct);

        Assert.True(await jobs.Started.WaitAsync(Soon, Ct)); // at once: no timer was made, none had to fire
        Assert.Equal((0, 0), (clock.Delaying.CurrentCount, clock.Fired));
        jobs.Finish();
        Assert.True((await second.Run!.WaitAsync(Soon, Ct)).Ok);
    }

    /// <summary>
    ///     A slot completes its continuations queued, never inside the loop's gate: a waiter calling back cannot hold the loop.
    /// </summary>
    [Fact]
    public async Task Waiter_ItsContinuationRunsOutsideTheLoopsGate()
    {
        var jobs = new HeldJobs();
        await using var requests = new AtlasRefreshRequests(jobs, new DelayClock());
        var first = await requests.RequestAsync(Ct);
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));
        var insideTheGate = first.Run!.ContinueWith(_ => requests.GateHeldByThisThread, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        jobs.Finish();

        Assert.False(await insideTheGate.WaitAsync(Soon, Ct));
        Assert.True((await first.Run.WaitAsync(Soon, Ct)).Ok);
    }

    /// <summary>With the wall clock set back, the wait is never longer than the interval.</summary>
    [Fact]
    public async Task Clock_SetBack_TheWaitForATurnIsNeverLongerThanTheInterval()
    {
        var jobs = new HeldJobs();
        var clock = new DelayClock();
        await using var requests = new AtlasRefreshRequests(jobs, clock);
        await RunToItsEndAsync(jobs, requests);
        clock.Back = TimeSpan.FromDays(1);

        var second = await requests.RequestAsync(Ct);

        Assert.True(await clock.Delaying.WaitAsync(Soon, Ct));
        Assert.Equal(AtlasRefreshRequests.MinInterval, clock.Due); // not a day and thirty seconds
        clock.Advance(AtlasRefreshRequests.MinInterval);
        Assert.True(await jobs.Started.WaitAsync(Soon, Ct));
        jobs.Finish();
        Assert.True((await second.Run!.WaitAsync(Soon, Ct)).Ok);
    }
}
