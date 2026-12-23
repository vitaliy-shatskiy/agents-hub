namespace AgentsHub.Contracts;

/// <summary>The figures <c>aghub perf</c> and the weekly <c>hook-perf</c> job take from the hook journal.</summary>
public static class HookRunStats
{
    public const string Low = "low", High = "high", Unknown = "unknown";

    /// <summary><see cref="Low" /> under <see cref="HookRunJournal.LowLoadPercent" />, <see cref="High" /> at or over it.</summary>
    public static string LoadBucket(double? load)
    {
        return load switch
        {
            null => Unknown,
            < HookRunJournal.LowLoadPercent => Low,
            _ => High
        };
    }

    /// <summary>The nearest-rank percentile of <paramref name="values" />; NaN for none.</summary>
    public static double Percentile(IEnumerable<double> values, double percent)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0)
            return double.NaN;
        var rank = (int)Math.Ceiling(percent / 100 * sorted.Length);
        return sorted[Math.Clamp(rank, 1, sorted.Length) - 1];
    }

    /// <summary>Per verb, then per load bucket in the order low, high, unknown.</summary>
    public static IReadOnlyList<HookRunSummary> ByVerbAndLoad(IEnumerable<HookRun> runs)
    {
        return
        [
            .. runs.GroupBy(r => (r.Verb, Load: LoadBucket(r.Load)))
                .OrderBy(g => g.Key.Verb, StringComparer.Ordinal).ThenBy(g => BucketOrder(g.Key.Load))
                .Select(g => new HookRunSummary(g.Key.Verb, g.Key.Load, g.Count(),
                    Percentile(g.Select(r => r.Ms), 50), Percentile(g.Select(r => r.Ms), 95),
                    g.Count(r => r.Ms > HookRunJournal.MissMs)))
        ];
    }

    private static int BucketOrder(string load)
    {
        return load switch { Low => 0, High => 1, _ => 2 };
    }
}
