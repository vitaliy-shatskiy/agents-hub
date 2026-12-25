namespace AgentsHub.Search.Tests;

public sealed class SimilarReportTests
{
    private static readonly SimilarReport Report = new([new(1, 2, 0.99f), new(3, 9, 0.98f), new(2, 3, 0.95f)], true, 4);

    /// <summary>A pair the owner kept apart is left out whichever way round it was kept; the rest keep their order.</summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void Without_APairKeptApart_LeftOutEitherWayRound(long a, long b)
    {
        var offered = Report.Without([(a, b)]);

        Assert.Equal([(3, 9), (2, 3)], offered.Pairs.Select(p => (p.FactA, p.FactB)));
        Assert.Equal((true, 4), (offered.VectorsUsed, offered.SkippedVectors));
    }

    [Fact]
    public void Without_PairsThatShareOneFactWithAKeptOne_Stay()
    {
        Assert.Equal(Report.Pairs, Report.Without([(1, 3), (2, 9)]).Pairs);
        Assert.Equal(Report.Pairs, Report.Without([]).Pairs);
    }
}
