using System.Globalization;

namespace AgentsHub.Search.Tests;

public sealed class HitOrderTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Each hit is its key, its score and the days since its change; the window is 30 days.</summary>
    [Theory]
    [InlineData("fact:F-1 0.5 0, task:B-1 0.6 90", "task:B-1 fact:F-1")] // a better match stays above a newer one
    [InlineData("fact:F-1 0.5 2, task:B-1 0.5 0", "task:B-1 fact:F-1")] // a tie of two recent: by date, not by key
    [InlineData("fact:F-1 0.5 31, task:B-1 0.5 0", "task:B-1 fact:F-1")] // a tie: the recent one first
    [InlineData("task:B-1 0.5 31, fact:F-1 0.5 90", "fact:F-1 task:B-1")] // a tie of two old: by key, whatever their dates
    [InlineData("fact:F-1 0.5 31, task:B-1 0.5 30", "task:B-1 fact:F-1")] // the window's last day is recent
    [InlineData("fact:F-2 0.5 1, fact:F-10 0.5 1", "fact:F-10 fact:F-2")] // changed at once: by key, ordinal
    public void ByScoreThenRecency_Hits_InOrder(string hits, string expected)
    {
        var parsed = hits.Split(", ").Select(h => h.Split(' ')).ToList();
        var changed = parsed.ToDictionary(h => h[0], h => Now.AddDays(-int.Parse(h[2], CultureInfo.InvariantCulture)),
            StringComparer.Ordinal);

        var order = HitOrder.ByScoreThenRecency(
            parsed.Select(h => (h[0], double.Parse(h[1], CultureInfo.InvariantCulture))), k => changed[k],
            Now.AddDays(-30));

        Assert.Equal(expected, string.Join(' ', order.Select(o => o.Key)));
    }
}
