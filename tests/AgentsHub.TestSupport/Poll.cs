using System.Diagnostics;
using System.Globalization;

namespace AgentsHub.TestSupport;

/// <summary>
///     A bounded poll on a condition that no signal or fake clock can report (another process, the file system): it returns
///     once the condition holds and throws <see cref="TimeoutException" /> naming what it waited for when the bound passes,
///     so an expired poll fails the test and never returns silently.
/// </summary>
public static class Poll
{
    /// <summary>The pause between two checks; the bound, not the tick, decides when the poll gives up.</summary>
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(20);

    public static Task UntilAsync(Func<bool> condition, string waitedFor, TimeSpan within, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(condition);
        return UntilAsync(() => Task.FromResult(condition()), waitedFor, within, ct);
    }

    public static async Task UntilAsync(Func<Task<bool>> condition, string waitedFor, TimeSpan within,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(condition);
        var started = Stopwatch.GetTimestamp();
        while (!await condition().ConfigureAwait(false))
        {
            if (Stopwatch.GetElapsedTime(started) >= within)
                throw new TimeoutException(string.Create(CultureInfo.InvariantCulture,
                    $"waited {within.TotalSeconds:0.###} s for {waitedFor}"));
            await Task.Delay(Tick, ct).ConfigureAwait(false);
        }
    }
}
