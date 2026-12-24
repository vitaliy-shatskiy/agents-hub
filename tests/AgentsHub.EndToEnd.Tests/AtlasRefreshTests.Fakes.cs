using AgentsHub.Core;
using AgentsHub.Scheduling;
using AgentsHub.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class AtlasRefreshTests
{
    private sealed class HeldJobs : IHubJobs
    {
        private int _lists;

        public TaskCompletionSource<JobOutcome> Gate { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string> Runs { get; } = [];

        public int RunCount
        {
            get
            {
                lock (Runs)
                {
                    return Runs.Count;
                }
            }
        }

        public SemaphoreSlim Started { get; } = new(0);

        public JobView? Job { get; set; } =
            new(AtlasRefreshRequests.Job, "atlas-refresh", "0 30 3 * * ?", true, null, null, null);

        /// <summary>
        ///     Overrides the n-th list (from 1). The request lists the job first and the loop lists it again before the run, so
        ///     2 is the loop's read of the first request.
        /// </summary>
        public Func<int, JobView?, JobView?>? OnList { get; set; }

        public Exception? Throws { get; set; }

        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>When set, a run that ended stays inside run-now until this completes - as a run's last write would hold it.</summary>
        public TaskCompletionSource? Leave { get; set; }

        public bool Left { get; private set; }

        /// <summary>A run does not see its token cancelled: it ends only when the test ends it.</summary>
        public bool IgnoresItsToken { get; set; }

        public bool IsRunning => false;

        public Task<JobView> UpsertAsync(string name, string kind, string cron, string? argsJson, ChangeContext ctx,
            CancellationToken ct)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<JobView>> ListAsync(CancellationToken ct)
        {
            var n = Interlocked.Increment(ref _lists);
            var job = OnList is { } on ? on(n, Job) : Job;
            return Task.FromResult<IReadOnlyList<JobView>>(job is null ? [] : [job]);
        }

        public async Task<JobOutcome> RunNowAsync(string name, ChangeContext ctx, CancellationToken ct)
        {
            lock (Runs)
            {
                Runs.Add(name);
            }

            var gate = Gate;
            Started.Release();
            if (Throws is { } failure)
                throw failure;
            await using var cancelled = IgnoresItsToken
                ? default
                : ct.Register(() =>
                {
                    gate.TrySetCanceled(ct);
                    Cancelled.TrySetResult();
                });
            try
            {
                // bounded by the hang guard: the token reaches the gate only through the registration above
                return await gate.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
            }
            finally
            {
                if (Leave is { } leave)
                    await leave.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
                Left = true;
            }
        }

        /// <summary>Ends the run in flight; the next gate is swapped in first, so no run reads an ended one.</summary>
        public void Finish(JobOutcome? outcome = null)
        {
            Swap().SetResult(outcome ?? new JobOutcome(true, "ok"));
        }

        public void Fail(Exception failure)
        {
            Swap().SetException(failure);
        }

        private TaskCompletionSource<JobOutcome> Swap()
        {
            var gate = Gate;
            Gate = new TaskCompletionSource<JobOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            return gate;
        }
    }

    /// <summary>
    ///     A fake clock that signals <see cref="Delaying" /> when a timer is registered: advance it only after the wait to be
    ///     ended has begun.
    /// </summary>
    private sealed class DelayClock() : FakeTimeProvider(new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero))
    {
        private Exception? _failure;
        private int _fired, _reads, _failAt;

        public SemaphoreSlim Delaying { get; } = new(0);

        /// <summary>Timers fired so far; a timer fires inside the <c>Advance</c> that reaches it.</summary>
        public int Fired => Volatile.Read(ref _fired);

        public TimeSpan Due { get; private set; }

        /// <summary>A wall clock set back by this much; the timers do not move.</summary>
        public TimeSpan Back { get; set; }

        /// <summary>The <paramref name="nth" /> reading of the clock from now (from 1) throws.</summary>
        public void FailRead(int nth, Exception failure)
        {
            _failure = failure;
            Volatile.Write(ref _reads, 0);
            Volatile.Write(ref _failAt, nth);
        }

        public override DateTimeOffset GetUtcNow()
        {
            if (Volatile.Read(ref _failAt) is not 0 and var at && Interlocked.Increment(ref _reads) == at)
                throw _failure!;
            return base.GetUtcNow() - Back;
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(s =>
            {
                Interlocked.Increment(ref _fired);
                callback(s);
            }, state, dueTime, period);
            Due = dueTime;
            Delaying.Release();
            return timer;
        }
    }

    private sealed class ThrowingLogger : ILogger<AtlasRefreshRequests>
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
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
            Interlocked.Increment(ref _calls);
            throw new ObjectDisposedException("the host's logger");
        }
    }

    private sealed class RecordingLogger : ILogger<AtlasRefreshRequests>
    {
        private readonly List<string> _said = [];

        public SemaphoreSlim Entry { get; } = new(0);

        public IReadOnlyList<string> Said
        {
            get
            {
                lock (_said)
                {
                    return [.. _said];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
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
            lock (_said)
            {
                _said.Add(formatter(state, exception));
            }

            Entry.Release();
        }
    }
}
