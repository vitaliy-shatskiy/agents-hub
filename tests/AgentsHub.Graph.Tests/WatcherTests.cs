using System.Threading.Channels;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>The watcher's batching by reported events and a moved clock; the guard only bounds a hang.</summary>
public sealed class WatcherTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TimeSpan Guard = TestTimeouts.Hang;
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(500);
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-watch-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private string At(string relative)
    {
        return Path.Combine(_root, relative);
    }

    private static TaskCompletionSource<T> Signal<T>()
    {
        return new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    [Fact]
    public async Task Burst_OnePathIsOneUnit_DirectoryChangeNeverBecomesItsSubtree()
    {
        var sub = Directory.CreateDirectory(At("sub")).FullName;
        await File.WriteAllTextAsync(Path.Combine(sub, "inside.md"), "x", None);
        var clock = new ManualClock();
        var got = Signal<IReadOnlyList<string>>();
        await using var watcher = new RepoWatcher(_root, Quiet, (b, _) =>
        {
            got.TrySetResult(b);
            return Task.CompletedTask;
        }, options: clock.Options());
        for (var i = 0; i < 50; i++)
            watcher.Notify(WatcherChangeTypes.Changed, At("a.md"));
        watcher.Notify(WatcherChangeTypes.Created, At("b.md"));
        watcher.Notify(WatcherChangeTypes.Changed,
            sub); // what Windows raises for the parent on an atomic save or a checkout
        watcher.Notify(WatcherChangeTypes.Changed, At(Path.Combine("obj", "skipped.md")));
        if (OperatingSystem.IsWindows())
            watcher.Notify(WatcherChangeTypes.Changed, At("A.MD"));
        await clock.ElapseAsync();
        Assert.Equal([At("a.md"), At("b.md")], await got.Task.WaitAsync(Guard, None));
        Assert.Equal(Quiet, clock.Waits[0]);
    }

    [Fact]
    public async Task MoreThanABatch_PendingDropped_FullRunAsked()
    {
        var clock = new ManualClock();
        var got = Signal<IReadOnlyList<string>>();
        var lost = Signal<bool>();
        var asked = 0;
        await using (var watcher = new RepoWatcher(_root, Quiet, (b, _) =>
                     {
                         got.TrySetResult(b);
                         return Task.CompletedTask;
                     }, onLost: () =>
                     {
                         Interlocked.Increment(ref asked);
                         lost.TrySetResult(true);
                     }, options: clock.Options(3)))
        {
            for (var i = 1; i <= 5; i++)
                watcher.Notify(WatcherChangeTypes.Changed, At($"f{i}.md"));
            await clock.ElapseAsync();
            Assert.Equal([At("f5.md")],
                await got.Task.WaitAsync(Guard, None)); // the fourth path dropped the batch; the fifth starts the next
            await lost.Task.WaitAsync(Guard, None);
        }

        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task WatcherError_RestartsAfterBackoff_ThenAsksFullRun_ThrowingCallbackLogged()
    {
        var clock = new ManualClock();
        var errors = new List<Exception>();
        var log = new List<string>();
        var logged = Signal<bool>();
        var got = Signal<IReadOnlyList<string>>();
        await using var watcher = new RepoWatcher(_root, Quiet, (b, _) =>
        {
            got.TrySetResult(b);
            return Task.CompletedTask;
        }, ex =>
        {
            lock (errors)
            {
                errors.Add(ex);
            }
        }, () => throw new InvalidOperationException("host down"), clock.Options(log: m =>
        {
            lock (log)
            {
                log.Add(m);
            }

            logged.TrySetResult(true);
        }));
        watcher.Notify(WatcherChangeTypes.Changed, At("lost.md"));
        watcher.NotifyError(new InternalBufferOverflowException("too many changes at once"));
        Assert.Equal(0, watcher.Restarts);
        await clock.ElapseAsync(); // the first wait is the debounce of lost.md or the backoff; either way the backoff follows
        if (clock.Waits[0] == Quiet)
            await clock.ElapseAsync();
        await logged.Task.WaitAsync(Guard, None);
        Assert.Equal(1, watcher.Restarts);
        Assert.Contains(TimeSpan.FromSeconds(1), clock.Waits);
        lock (errors)
        {
            Assert.Equal("too many changes at once", Assert.Single(errors).Message);
        }

        lock (log)
        {
            Assert.Contains("onLost threw", Assert.Single(log), StringComparison.Ordinal);
        }

        Assert.False(got.Task.IsCompleted); // the paths pending at the error were dropped: the full run reads them
        watcher.Notify(WatcherChangeTypes.Created, At("after.md")); // the rebuilt watcher still batches
        await clock.ElapseAsync();
        Assert.Equal([At("after.md")], await got.Task.WaitAsync(Guard, None));
    }

    [Fact]
    public async Task BatchThrows_ErrorReported_NextBatchStillComes()
    {
        var clock = new ManualClock();
        var failed = Signal<Exception>();
        var second = Signal<IReadOnlyList<string>>();
        var calls = 0;
        await using var watcher = new RepoWatcher(_root, Quiet, (b, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                throw new InvalidOperationException("sync throw");
            second.TrySetResult(b);
            return Task.CompletedTask;
        }, ex => failed.TrySetResult(ex), options: clock.Options());
        watcher.Notify(WatcherChangeTypes.Created, At("a.md"));
        await clock.ElapseAsync();
        Assert.Equal("sync throw", (await failed.Task.WaitAsync(Guard, None)).Message);
        watcher.Notify(WatcherChangeTypes.Created, At("b.md"));
        await clock.ElapseAsync();
        Assert.Equal([At("b.md")], await second.Task.WaitAsync(Guard, None));
    }

    // a stop must not return while the batch it cancelled still runs: the host then closes the database it reads
    [Fact]
    public async Task StopAsync_CancelsTheRunningBatch_ReturnsOnlyWhenItHasEnded()
    {
        var clock = new ManualClock();
        var running = Signal<bool>();
        var cancelled = Signal<bool>();
        var release = Signal<bool>();
        var ended = false;
        await using var watcher = new RepoWatcher(_root, Quiet, async (_, ct) =>
        {
            running.TrySetResult(true);
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct).WaitAsync(Guard, None);
            }
            finally
            {
                cancelled.TrySetResult(true);
                // what a batch still does once its token is cancelled: a read that ends, a git that is ended
                await release.Task.WaitAsync(Guard, None);
                Volatile.Write(ref ended, true);
            }
        }, options: clock.Options());
        watcher.Notify(WatcherChangeTypes.Changed, At("a.md"));
        await clock.ElapseAsync();
        await running.Task.WaitAsync(Guard,
            None); // a stop before the batch started drops its paths: no batch would run at all

        var stop = watcher.StopAsync();

        await cancelled.Task.WaitAsync(Guard, None);
        Assert.False(stop.IsCompleted, "the stop returned while its batch still ran");
        release.SetResult(true);
        await stop.WaitAsync(Guard, None);
        Assert.True(Volatile.Read(ref ended));
    }

    /// <summary>The loop's waits end when the test says so, and the clock moves by exactly the wait.</summary>
    private sealed class ManualClock
    {
        private readonly Lock _gate = new();
        private readonly Channel<bool> _waiting = Channel.CreateUnbounded<bool>();
        private TaskCompletionSource? _done;
        private long _now;

        public List<TimeSpan> Waits { get; } = [];

        private long NowMs()
        {
            lock (_gate)
            {
                return _now;
            }
        }

        private Task DelayAsync(TimeSpan wait, CancellationToken ct)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                _done = done;
                Waits.Add(wait);
            }

            Assert.True(_waiting.Writer.TryWrite(true));
            return done.Task.WaitAsync(ct);
        }

        /// <summary>Waits until the loop waits, then lets that wait elapse.</summary>
        public async Task ElapseAsync()
        {
            await _waiting.Reader.ReadAsync(None).AsTask()
                .WaitAsync(Guard, None); // a timeout here: the loop never started to wait
            lock (_gate)
            {
                _now += (long)Waits[^1].TotalMilliseconds;
                _done!.SetResult();
            }
        }

        public WatcherOptions Options(int maxBatch = 2000, Action<string>? log = null)
        {
            return new WatcherOptions(maxBatch, log, NowMs, DelayAsync);
        }
    }
}
