using AgentsHub.Contracts;

namespace AgentsHub.Sessions.HookPerf;

/// <summary>
/// Compares p95 wall ms per verb and load bucket, this week against the baseline before it.
/// Bucketing by load lets a rarely idle machine still be judged; runs of unknown load are never judged.
/// </summary>
public static class HookPerfReport
{
    public const int MinRuns = 200;
    public const double WorseBy = 0.20;
    public static readonly TimeSpan Week = TimeSpan.FromDays(7);
    public static readonly TimeSpan Baseline = TimeSpan.FromDays(28);

    private static readonly string[] Judged = [HookRunStats.Low, HookRunStats.High];

    public static IReadOnlyList<HookPerfVerb> Compare(IEnumerable<HookRun> runs, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var weekStart = (now - Week).UtcDateTime;
        var baselineStart = (now - Week - Baseline).UtcDateTime;
        var end = now.UtcDateTime;
        return
        [
            .. runs.Where(r => r.At > baselineStart && r.At <= end)
                .GroupBy(r => (r.Verb, Load: HookRunStats.LoadBucket(r.Load)))
                .Where(g => Judged.Contains(g.Key.Load, StringComparer.Ordinal))
                .OrderBy(g => g.Key.Verb, StringComparer.Ordinal).ThenBy(g => Array.IndexOf(Judged, g.Key.Load))
                .Select(g => Bucket(g.Key.Verb, g.Key.Load, [.. g.Where(r => r.At > weekStart).Select(r => r.Ms)],
                    [.. g.Where(r => r.At <= weekStart).Select(r => r.Ms)]))
        ];
    }

    private static HookPerfVerb Bucket(string verb, string load, IReadOnlyList<double> week,
        IReadOnlyList<double> baseline)
    {
        double? p95 = week.Count > 0 ? HookRunStats.Percentile(week, 95) : null;
        double? before = baseline.Count > 0 ? HookRunStats.Percentile(baseline, 95) : null;
        // the ratio, not a product: 120 against 100 is exactly 20 % worse
        var regressed = week.Count >= MinRuns && baseline.Count >= MinRuns && before > 0 &&
                        p95 / before >= 1 + WorseBy;
        return new HookPerfVerb(verb, load, week.Count, p95, baseline.Count, before, regressed);
    }
}
