using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.TestSupport;

/// <summary>
///     A fake clock that counts the timers armed on it and the timer callbacks it fired, and completes a source given to
///     <see cref="SignalNextTimer" /> once the next timer exists. <see cref="FakeTimeProvider.Advance" /> fires every timer it
///     makes due on the calling thread, so <see cref="Fired" /> read right after it proves whether anything woke; a timer
///     counted in <see cref="Armed" /> already exists, so an <c>Advance</c> after reading the count reaches it.
/// </summary>
public sealed class CountingClock(DateTimeOffset start) : FakeTimeProvider(start)
{
    private int _armed;
    private int _fired;
    private TaskCompletionSource? _nextTimer;

    /// <summary>Timers created on this clock; a <c>Task.Delay</c> or a timed <c>CancellationTokenSource</c> over it creates one.</summary>
    public int Armed => Volatile.Read(ref _armed);

    public int Fired => Volatile.Read(ref _fired);

    public void SignalNextTimer(TaskCompletionSource created)
    {
        Volatile.Write(ref _nextTimer, created);
    }

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(s =>
        {
            Interlocked.Increment(ref _fired);
            callback(s);
        }, state, dueTime, period);
        Interlocked.Increment(ref _armed);
        Interlocked.Exchange(ref _nextTimer, null)?.TrySetResult();
        return timer;
    }
}
