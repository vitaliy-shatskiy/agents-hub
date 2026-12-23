namespace AgentsHub.Search.Tests;

public sealed class RankFusionTests
{
    private static readonly RankFusion Fusion = new();

    [Fact]
    public void TextbookExample()
    {
        // a: 1st and 3rd; b: 2nd and 1st; c: 3rd only; d: 2nd only (Cormack et al., k = 60, ranks from 1)
        var fused = Fusion.Fuse([["a", "b", "c"], ["b", "d", "a"]]);
        Assert.Equal(["b", "a", "d", "c"], fused.Select(f => f.Key));
        Assert.Equal(1.0 / 62 + 1.0 / 61, fused[0].Score, 12);
        Assert.Equal(1.0 / 61 + 1.0 / 63, fused[1].Score, 12);
        Assert.Equal(1.0 / 62, fused[2].Score, 12);
        Assert.Equal(1.0 / 63, fused[3].Score, 12);
    }

    [Fact]
    public void SingleRanking_FirstScoresOneOver61()
    {
        var fused = Fusion.Fuse([["x"]]);
        Assert.Equal(1.0 / 61, Assert.Single(fused).Score, 12);
        Assert.Equal(1.0 / 11, Fusion.Fuse([["x"]], 10)[0].Score, 12);
    }

    [Fact]
    public void Ties_ByKey()
    {
        var fused = Fusion.Fuse([["task:B-1"], ["fact:F-2"], ["fact:F-10"]]);
        Assert.Equal(["fact:F-10", "fact:F-2", "task:B-1"], fused.Select(f => f.Key));
        Assert.Single(fused.Select(f => f.Score).Distinct());
    }

    [Fact]
    public void Duplicate_CountsOncePerRanking_AtItsBestPlace()
    {
        var fused = Fusion.Fuse([["a", "a", "b"]]);
        Assert.Equal(1.0 / 61, fused.Single(f => f.Key == "a").Score, 12);
        Assert.Equal(1.0 / 63, fused.Single(f => f.Key == "b").Score, 12);
    }

    [Fact]
    public void EmptyRankings()
    {
        Assert.Empty(Fusion.Fuse([]));
        Assert.Empty(Fusion.Fuse([[], []]));
        Assert.Equal(["a"], Fusion.Fuse([[], ["a"]]).Select(f => f.Key));
    }
}