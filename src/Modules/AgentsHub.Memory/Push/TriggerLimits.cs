using System.Text.RegularExpressions;

namespace AgentsHub.Memory.Push;

/// <summary>The wall-clock limits of rule triggers. Tests of what fires pass <see cref="Unbounded"/>.</summary>
public sealed record TriggerLimits
{
    /// <param name="probeTimeout">Positive, or infinite.</param>
    /// <param name="matchTimeout">Positive, or infinite.</param>
    /// <param name="callBudget">Positive.</param>
    public TriggerLimits(TimeSpan probeTimeout, TimeSpan matchTimeout, TimeSpan callBudget)
    {
        ProbeTimeout = Timeout(probeTimeout, nameof(probeTimeout));
        MatchTimeout = Timeout(matchTimeout, nameof(matchTimeout));
        if (callBudget <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(callBudget), callBudget, "a trigger call budget is positive");
        CallBudget = callBudget;
    }

    public TimeSpan ProbeTimeout { get; }
    public TimeSpan MatchTimeout { get; }
    public TimeSpan CallBudget { get; }

    public static TriggerLimits Default { get; } =
        new(FactTriggers.ProbeTimeout, FactTriggers.MatchTimeout, FactPushService.MatchBudget);

    public static TriggerLimits Unbounded { get; } =
        new(Regex.InfiniteMatchTimeout, Regex.InfiniteMatchTimeout, TimeSpan.MaxValue);

    private static TimeSpan Timeout(TimeSpan value, string name)
    {
        return value > TimeSpan.Zero || value == Regex.InfiniteMatchTimeout
            ? value
            : throw new ArgumentOutOfRangeException(name, value,
                "a trigger timeout is positive, or Regex.InfiniteMatchTimeout");
    }
}