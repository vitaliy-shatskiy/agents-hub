using AgentsHub.Memory.BackFlow;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.Memory.Tests;

public sealed class WatcherTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Debouncer_DueOnlyAfterTwoQuietSeconds_CoalescedPerPath()
    {
        var d = new ChangeDebouncer(Quiet, Quiet * MemoryWatcher.MaxWaitFactor);
        d.Add("/m/a.md", T0);
        d.Add("/m/a.md", T0.AddSeconds(1));
        d.Add("/m/b.md", T0.AddSeconds(0.5));
        Assert.Equal(T0.AddSeconds(2.5), d.NextDue);
        Assert.Empty(d.TakeDue(T0.AddSeconds(2.4)));
        Assert.Equal(["/m/b.md"], d.TakeDue(T0.AddSeconds(2.5)));
        Assert.Empty(d.TakeDue(T0.AddSeconds(2.99)));
        Assert.Equal(["/m/a.md"], d.TakeDue(T0.AddSeconds(3)));
        Assert.Equal(0, d.Count);
        Assert.Null(d.NextDue);
    }

    [Fact]
    public void Debouncer_ConstantChurn_DueAfterTheMaximumWait()
    {
        var d = new ChangeDebouncer(Quiet, Quiet * MemoryWatcher.MaxWaitFactor);
        for (var s = 0; s <= 20; s++)
            d.Add("/m/a.md", T0.AddSeconds(s));
        Assert.Equal(T0.AddSeconds(10), d.NextDue);
        Assert.Equal(["/m/a.md"], d.TakeDue(T0.AddSeconds(20)));
    }

    [Fact]
    public async Task Watcher_RescansAtStart_AndAfterLostEvents_AndHourly()
    {
        var time = new CountingClock(T0);
        using var events = new Events();
        var rescans = 0;
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitingAfterSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var third = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new List<Exception>();
        await using (var w = new MemoryWatcher(["/m"], (_, _) => Task.CompletedTask, _ =>
                     {
                         var n = Interlocked.Increment(ref rescans);
                         if (n == 1)
                             first.TrySetResult();
                         if (n == 2) // the loop's next timer is its wait for the hourly rescan, scheduled after this rescan
                             time.SignalNextTimer(waitingAfterSecond);
                         if (n == 3)
                             third.TrySetResult();
                         return Task.CompletedTask;
                     }, time, e =>
                     {
                         lock (errors)
                         {
                             errors.Add(e);
                         }
                     }, _ => events))
        {
            w.Start();
            await first.Task.WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
            events.Lose(new InternalBufferOverflowException("lost"));
            // advancing before the loop has scheduled the next rescan would move that rescan an hour on
            await waitingAfterSecond.Task.WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
            time.Advance(MemoryWatcher.DefaultRescan);
            await third.Task.WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
        }

        Assert.IsType<InternalBufferOverflowException>(Assert.Single(errors));
    }

    /// <summary>Moves the fake clock a step per poll until <paramref name="done" /> completes; the loop signals no step it took, so the poll is bounded and its expiry fails the test.</summary>
    internal static async Task DriveAsync(FakeTimeProvider time, Task done)
    {
        var steps = 0;
        await Poll.UntilAsync(() =>
        {
            if (done.IsCompleted)
                return true;
            if (steps++ < 600)
                time.Advance(TimeSpan.FromMilliseconds(100));
            return false;
        }, "the watcher's callback under a fake clock moved 100 ms a step", TestTimeouts.Hang,
            TestContext.Current.CancellationToken);
        await done.WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Watcher_FailingCallback_Reported_NextBatchStillComes()
    {
        var time = new FakeTimeProvider(T0);
        using var events = new Events();
        var errors = new List<Exception>();
        var calls = 0;
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (var w = new MemoryWatcher(["/m"], (paths, _) =>
                     {
                         if (Interlocked.Increment(ref calls) == 1)
                         {
                             first.TrySetResult();
                             throw new InvalidOperationException("boom");
                         }

                         done.TrySetResult();
                         return Task.CompletedTask;
                     }, _ => Task.CompletedTask, time, e =>
                     {
                         lock (errors)
                         {
                             errors.Add(e);
                         }
                     }, _ => events))
        {
            w.Start();
            events.Raise("/m/a.md");
            await DriveAsync(time, first.Task);
            events.Raise("/m/b.md");
            await DriveAsync(time, done.Task);
        }

        Assert.IsType<InvalidOperationException>(Assert.Single(errors));
    }

    [Fact]
    public async Task RealWatcher_TempDirectory_SeesAWrite()
    {
        var dir = Directory.CreateTempSubdirectory("aghub-watch-").FullName;
        try
        {
            var path = Path.Combine(dir, "card.md");
            var seen = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions
                .RunContinuationsAsynchronously);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using (var w = new MemoryWatcher([dir], (paths, _) =>
                         {
                             if (paths.Contains(path, StringComparer.Ordinal))
                                 seen.TrySetResult(paths);
                             return Task.CompletedTask;
                         }, _ =>
                         {
                             started.TrySetResult();
                             return Task.CompletedTask;
                         }, TimeProvider.System, quiet: TimeSpan.FromMilliseconds(100)))
            {
                w.Start();
                await started.Task.WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
                await File.WriteAllTextAsync(path, "A fact.\n", Ct);
                Assert.Contains(path,
                    await seen.Task.WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken),
                    StringComparer.Ordinal);
            }
        }
        finally
        {
            TempDirs.DeleteTree(dir);
        }
    }

    private sealed class Events : IFileEvents
    {
        private Action<string>? _changed;
        private Action<Exception>? _lost;

        public void Start(Action<string> changed, Action<Exception> lost)
        {
            (_changed, _lost) = (changed, lost);
        }

        public void Dispose()
        {
        }

        public void Raise(string path)
        {
            _changed!(path);
        }

        public void Lose(Exception ex)
        {
            _lost!(ex);
        }
    }
}