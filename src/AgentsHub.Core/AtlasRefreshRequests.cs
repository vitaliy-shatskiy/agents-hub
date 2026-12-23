using AgentsHub.Scheduling;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Core;

/// <summary>
///     How a requested refresh ended: outcome and recorded generation (0: none). <paramref name="NotRun" />: why it did
///     not run.
/// </summary>
public readonly record struct AtlasRefreshEnded(bool Ok, long GenerationId, string? NotRun = null);

/// <summary>Whether one request queued or joined a run (<see cref="Run" />, queued at <see cref="SinceUnixMs" />), or why not.</summary>
public sealed record AtlasRefreshAnswer(
    bool Queued,
    bool Coalesced,
    long SinceUnixMs,
    Task<AtlasRefreshEnded>? Run,
    string? NotQueued = null);

/// <summary>
///     Requested runs of the <c>atlas-refresh</c> job through the run-now path (D169, D183, D37), so a requested and a
///     scheduled run never overlap. At most one requested run at a time: a request joins the waiting one, or during a run
///     asks for exactly one trailing run. Runs start at least <see cref="MinInterval" /> apart. A disabled or missing
///     job queues nothing. Whatever a slot throws is its failed end and the loop goes on. On hub stop the run in flight
///     is cancelled and awaited at most <see cref="StopWait" />. <paramref name="lastGeneration" /> reads the newest
///     generation id: a run's generation is the one that appeared during it.
/// </summary>
public sealed partial class AtlasRefreshRequests(
    IHubJobs jobs,
    TimeProvider time,
    ILogger<AtlasRefreshRequests>? log = null,
    Func<CancellationToken, Task<long>>? lastGeneration = null,
    CancellationToken stopping = default) : IAsyncDisposable
{
    public const string Job = "atlas-refresh";

    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan StopWait = TimeSpan.FromSeconds(15);

    private readonly Lock _gate = new();
    private Slot? _current, _next;
    private DateTimeOffset? _lastEnd;
    private Task? _loop;
    private int _unsaid;

    /// <summary>The wall-clock bound of the stop wait: a hub on a fake clock never waits forever. A test shortens it.</summary>
    internal TimeSpan WallStopWait { get; init; } = StopWait;

    /// <summary>The run queued or in flight, null when there is none: a test awaits it.</summary>
    public Task<AtlasRefreshEnded>? Current
    {
        get
        {
            lock (_gate)
            {
                return _current?.Done.Task;
            }
        }
    }

    /// <summary>Failures the logger did not take because it threw (disposed while the hub stops).</summary>
    public int Unsaid => Volatile.Read(ref _unsaid);

    /// <summary>Whether this thread holds the loop's gate: a waiter's continuation never runs inside it.</summary>
    internal bool GateHeldByThisThread => _gate.IsHeldByCurrentThread;

    /// <summary>Awaits the cancelled run so nothing of it outlives the store, at most <see cref="StopWait" />. Never throws.</summary>
    public async ValueTask DisposeAsync()
    {
        Task? loop;
        lock (_gate)
        {
            loop = _loop;
        }

        if (loop is null)
            return;
        var waited = loop.WaitAsync(StopWait, time);
        // a clock nobody moves (a test hub's fake one) never ends the wait by itself: the wall clock bounds it too
        using var wall = new CancellationTokenSource();
        await Task.WhenAny(waited, Task.Delay(WallStopWait, TimeProvider.System, wall.Token)).ConfigureAwait(false);
        await wall.CancelAsync().ConfigureAwait(false);
        if (!waited.IsCompletedSuccessfully)
            Say($"the run did not end within {StopWait.TotalSeconds:0} s of the hub's stop");
    }

    /// <summary>Queues one run, or joins the one that covers this request.</summary>
    public async Task<AtlasRefreshAnswer> RequestAsync(CancellationToken ct)
    {
        if (NotQueued(await JobAsync(ct).ConfigureAwait(false)) is { } why)
            return new AtlasRefreshAnswer(false, false, 0, null, why);
        lock (_gate)
        {
            // the clock first: one that throws is this request's failure and leaves no slot behind
            var now = time.GetUtcNow().ToUnixTimeMilliseconds();
            if (_current is null)
            {
                var slot = new Slot(now);
                // the loop before its slot: a loop that could not be started leaves no slot behind (it reads the slot under this gate)
                _loop = Task.Run(LoopAsync, CancellationToken.None);
                _current = slot;
                return new AtlasRefreshAnswer(true, false, now, slot.Done.Task);
            }

            if (!_current.Started)
                return new AtlasRefreshAnswer(false, true, _current.Since, _current.Done.Task);
            // in flight: it may have read past what this request is about - one trailing run, which later requests join
            _next ??= new Slot(now);
            return new AtlasRefreshAnswer(false, true, _next.Since, _next.Done.Task);
        }
    }

    private async Task<JobView?> JobAsync(CancellationToken ct)
    {
        return (await jobs.ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(j => j.Name == Job);
    }

    /// <summary>Why a job queues or runs nothing; null: it is there and enabled.</summary>
    private static string? NotQueued(JobView? job)
    {
        return job is null ? $"not queued: this hub has no {Job} job" :
            job.Enabled ? null : $"not queued: the {Job} job is disabled";
    }

    /// <summary>Runs the queued slot, then the trailing one a request asked for meanwhile, until none is left.</summary>
    private async Task LoopAsync()
    {
        // Invariant: when no loop runs, no slot is pending and every waiter has its end.
        // - the loop leaves at one place only: _current null under the gate, after the trailing slot was promoted;
        // - everything of a slot that can throw runs in the slot's own task (RunSlotAsync) and becomes its failed end;
        // - the block under the gate below only writes fields, sets a flag and calls TrySetResult, none of which throws;
        // - after it only Say runs, which takes the logger's own failure.
        // So this task never faults. A job that ignores its token keeps its slot pending, bounded for the stop by StopWait.
        while (true)
        {
            Slot slot;
            lock (_gate)
            {
                slot = _current!;
            }

            var run = RunSlotAsync(slot);
            await Task.WhenAny(run).ConfigureAwait(false);
            var ended = run.IsCompletedSuccessfully ? await run.ConfigureAwait(false) : new AtlasRefreshEnded(false, 0);
            bool idle;
            lock (_gate)
            {
                // no trailing run on a hub that stops: its waiters get the failed end
                var dropped = stopping.IsCancellationRequested ? _next : null;
                (_current, _next) = (dropped is null ? _next : null, null);
                idle = _current is null;
                slot.Done.TrySetResult(ended);
                dropped?.Done.TrySetResult(new AtlasRefreshEnded(false, 0));
            }

            // every failed end is logged except one: the hub's own stop ending a slot that waits for its turn
            if (run.Exception?.GetBaseException() is { } failure)
                Say(failure);
            else if (run.IsCanceled && !stopping.IsCancellationRequested)
                Say("cancelled, not by the hub's stop");
            if (idle)
                return;
        }
    }

    /// <summary>
    ///     One slot: the wait, the job read again, the run, and the clock's reading of its end only when the run was entered,
    ///     so a slot that did not run sets no interval.
    /// </summary>
    private async Task<AtlasRefreshEnded> RunSlotAsync(Slot slot)
    {
        var ran = false;
        try
        {
            DateTimeOffset? last;
            lock (_gate)
            {
                last = _lastEnd;
            }

            if (last is { } end)
            {
                // never longer than the interval: a wall clock set back must not leave the slot waiting for hours
                var wait = end + MinInterval - time.GetUtcNow();
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait < MinInterval ? wait : MinInterval, time, stopping).ConfigureAwait(false);
            }

            // run-now runs a disabled job, so the job is read again right before the run
            if (NotQueued(await JobAsync(stopping).ConfigureAwait(false)) is { } why)
                return new AtlasRefreshEnded(false, 0, why);
            lock (_gate)
            {
                slot.Started = true;
            }

            ran = true;
            return await RunAsync().ConfigureAwait(false);
        }
        finally
        {
            if (ran)
                MarkEnd();
        }
    }

    /// <summary>A clock that throws changes no run's result; the next run waits from the last end that was read.</summary>
    private void MarkEnd()
    {
        try
        {
            var now = time.GetUtcNow();
            lock (_gate)
            {
                _lastEnd = now;
            }
        }
#pragma warning disable CA1031 // whatever the clock throws: the run keeps its result, the failure is said
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Say(ex);
        }
    }

    private async Task<AtlasRefreshEnded> RunAsync()
    {
        try
        {
            var before = lastGeneration is null ? 0 : await lastGeneration(stopping).ConfigureAwait(false);
            var outcome = await jobs.RunNowAsync(Job, ChangeContext.Hub, stopping).ConfigureAwait(false);
            if (!outcome.Ok)
                Say(outcome.Detail);
            // a run that failed after it wrote is a generation too
            var after = lastGeneration is null ? 0 : await lastGeneration(stopping).ConfigureAwait(false);
            return new AtlasRefreshEnded(outcome.Ok, after > before ? after : 0);
        }
        // the job's refusals, the hub stopping and store failures; any other type is read from the slot's task by the loop
        catch (Exception ex) when (ex is NotFoundException or RefusedException or InvalidOperationException
                                       or OperationCanceledException
                                       or DbUpdateException or SqliteException or IOException)
        {
            Say(ex.Message);
            return new AtlasRefreshEnded(false, 0);
        }
    }

    private void Say(Exception failure)
    {
        Say(() => $"{failure.GetType().Name}: {failure.Message}");
    }

    private void Say(string reason)
    {
        Say(() => reason);
    }

    /// <summary>Logs a failure and throws nothing: a throwing logger or message is counted (<see cref="Unsaid" />).</summary>
    private void Say(Func<string> reason)
    {
        if (log is null)
            return;
        try
        {
            LogFailed(log, reason());
        }
#pragma warning disable CA1031 // whatever the logger throws: the loop and the hub's stop go on, the failure is counted
        catch (Exception)
#pragma warning restore CA1031
        {
            Interlocked.Increment(ref _unsaid);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "atlas refresh requested by an owner process: {Reason}")]
    static partial void LogFailed(ILogger logger, string reason);

    private sealed class Slot(long since)
    {
        public long Since { get; } = since;

        public bool Started { get; set; }

        public TaskCompletionSource<AtlasRefreshEnded> Done { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}