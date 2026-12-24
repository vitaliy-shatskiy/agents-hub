namespace AgentsHub.TestSupport;

/// <summary>
///     Runs code that waits on a <see cref="CountingClock" />: whenever the task has not finished, the drive waits until a
///     timer of the clock waits (created and not fired yet), moves the clock one step and lets the task run. Between two
///     waits (a caught timeout, the next request being built) the clock stands, so the run meets each of its waits on the
///     clock however long its own code takes on the machine; past the tick budget the drive throws, so a run that never
///     ends fails the test.
/// </summary>
public static class FakeClockDrive
{
    /// <summary>Starts and drives <paramref name="start" />; <paramref name="beforeTick" /> lets a simulated peer act between two ticks.</summary>
    public static async Task<T> DriveAsync<T>(Func<Task<T>> start, CountingClock time, TimeSpan step, int maxTicks, Action? beforeTick = null)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(time);
        var run = start();
        var tick = 0;
        while (!run.IsCompleted)
        {
            if (++tick > maxTicks)
                throw new TimeoutException($"the run did not finish within {maxTicks} ticks of {step.TotalMilliseconds} ms");
            beforeTick?.Invoke();
            await UntilWaitingAsync(time, run);
            if (run.IsCompleted)
                break;
            time.Advance(step);
            await Task.Yield();
        }

        return await run;
    }

    public static Task DriveAsync(Func<Task> start, CountingClock time, TimeSpan step, int maxTicks)
    {
        ArgumentNullException.ThrowIfNull(start);
        return DriveAsync(async () =>
        {
            await start();
            return true;
        }, time, step, maxTicks);
    }

    // the signal is set before the counts are read: a timer created after the read completes it; the hang bound fails the test
    private static async Task UntilWaitingAsync(CountingClock clock, Task run)
    {
        while (clock.Armed <= clock.Fired && !run.IsCompleted)
        {
            var created = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            clock.SignalNextTimer(created);
            if (clock.Armed > clock.Fired)
                return;
            await Task.WhenAny(run, created.Task).WaitAsync(TestTimeouts.Hang);
        }
    }
}
