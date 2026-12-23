namespace AgentsHub.Graph.Tests;

/// <summary><see cref="SetCut" />: a set's node cut over its limit, a fair share per kind.</summary>
public sealed class SetCutTests
{
    private static List<(long Id, string Kind)> Nodes(params (string Kind, int Count)[] kinds)
    {
        var id = 0L;
        return [.. kinds.SelectMany(k => Enumerable.Range(0, k.Count).Select(_ => (++id, k.Kind)))];
    }

    [Fact]
    public void FairByKind_UnderTheLimit_AllInOrder()
    {
        var nodes = Nodes(("script", 3), ("config", 2));

        Assert.Equal(nodes, SetCut.FairByKind(nodes, n => n.Kind, 5));
    }

    /// <summary>
    ///     Given 10 scripts, 4 files and 1 config written in that order, when cut to 9, then the config and 4 files stay
    ///     (under their share) and the scripts take the remaining 4, the lowest ids first, in id order.
    /// </summary>
    [Fact]
    public void FairByKind_OverTheLimit_SmallKindsWhole_LargeKindTheRest()
    {
        var nodes = Nodes(("script", 10), ("file", 4), ("config", 1));

        var kept = SetCut.FairByKind(nodes, n => n.Kind, 9);

        Assert.Equal([1L, 2, 3, 4, 11, 12, 13, 14, 15], kept.Select(n => n.Id));
    }

    /// <summary>Given two kinds of five and a limit of five, when cut, then the later kind in name order takes the odd one.</summary>
    [Fact]
    public void FairByKind_EqualKinds_SplitEvenly()
    {
        var nodes = Nodes(("a", 5), ("b", 5));

        var kept = SetCut.FairByKind(nodes, n => n.Kind, 5);

        Assert.Equal([1L, 2, 6, 7, 8], kept.Select(n => n.Id));
    }

    /// <summary>
    ///     Given every mix of three kinds of 0 to 6 nodes and every limit, when cut, then exactly min(limit, total) distinct
    ///     nodes stay, and once the limit reaches the number of kinds present every kind keeps at least one.
    /// </summary>
    [Fact]
    public void FairByKind_EveryMix_KeepsExactlyTheLimit_NoKindStarved()
    {
        foreach (var (a, b, c) in from a in Enumerable.Range(0, 7)
                                  from b in Enumerable.Range(0, 7)
                                  from c in Enumerable.Range(0, 7)
                                  select (a, b, c))
        {
            var nodes = Nodes(("a", a), ("b", b), ("c", c));
            for (var limit = 1; limit <= nodes.Count + 1; limit++)
            {
                var kept = SetCut.FairByKind(nodes, n => n.Kind, limit);
                Assert.Equal(Math.Min(limit, nodes.Count), kept.Distinct().Count());
                Assert.Equal(Math.Min(limit, nodes.Count), kept.Count);
                var present = new[] { a, b, c }.Count(n => n > 0);
                if (limit >= present)
                    Assert.Equal(present, kept.Select(n => n.Kind).Distinct(StringComparer.Ordinal).Count());
            }
        }
    }
}
