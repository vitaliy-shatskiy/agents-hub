using AgentsHub.Ubt.Readiness;
using S = AgentsHub.Ubt.Domain.ItemStatus;

namespace AgentsHub.Ubt.Tests;

public class ReadinessCalculatorTests
{
    private static Dictionary<long, S> St(params (long id, S s)[] xs)
    {
        return xs.ToDictionary(x => x.id, x => x.s);
    }

    [Fact]
    public void Blocks_BlocksTargetUntilBlockerClosed()
    {
        var edges = new[] { new Edge(1, 2, LinkTypes.Blocks) };
        Assert.True(ReadinessCalculator.Compute(St((1, S.Open), (2, S.Open)), edges)[2]);
        Assert.False(ReadinessCalculator.Compute(St((1, S.Done), (2, S.Open)), edges)[2]);
        Assert.False(ReadinessCalculator.Compute(St((1, S.Dropped), (2, S.Open)), edges)[2]);
    }

    [Fact]
    public void FanIn_StaysBlockedUntilAllBlockersClosed()
    {
        var edges = new[] { new Edge(1, 3, LinkTypes.Blocks), new Edge(2, 3, LinkTypes.Blocks) };
        Assert.True(ReadinessCalculator.Compute(St((1, S.Done), (2, S.Open), (3, S.Open)), edges)[3]);
        Assert.False(ReadinessCalculator.Compute(St((1, S.Done), (2, S.Done), (3, S.Open)), edges)[3]);
    }

    [Fact]
    public void BlockedParent_BlocksChildrenTransitively()
    {
        var edges = new[]
        {
            new Edge(9, 1, LinkTypes.Blocks), new Edge(1, 2, LinkTypes.ParentChild),
            new Edge(2, 3, LinkTypes.ParentChild)
        };
        var r = ReadinessCalculator.Compute(St((9, S.Open), (1, S.Open), (2, S.Open), (3, S.Open)), edges);
        Assert.True(r[1]);
        Assert.True(r[2]);
        Assert.True(r[3]);
    }

    [Fact]
    public void WaitsFor_BlocksWaiterUntilTargetClosed()
    {
        var edges = new[] { new Edge(1, 2, LinkTypes.WaitsFor) };
        Assert.True(ReadinessCalculator.Compute(St((1, S.Open), (2, S.InProgress)), edges)[1]);
        Assert.False(ReadinessCalculator.Compute(St((1, S.Open), (2, S.Done)), edges)[1]);
    }

    [Fact]
    public void ConditionalBlocks_BlocksTargetUntilBlockerClosed()
    {
        var edges = new[] { new Edge(1, 2, LinkTypes.ConditionalBlocks) };
        Assert.True(ReadinessCalculator.Compute(St((1, S.Open), (2, S.Open)), edges)[2]);
        Assert.False(ReadinessCalculator.Compute(St((1, S.Open), (2, S.Open)), edges)[1]);
        Assert.False(ReadinessCalculator.Compute(St((1, S.Done), (2, S.Open)), edges)[2]);
        Assert.False(ReadinessCalculator.Compute(St((1, S.Dropped), (2, S.Open)), edges)[2]);
    }

    [Fact]
    public void ClosedTask_IsNeverBlocked()
    {
        var edges = new[] { new Edge(1, 2, LinkTypes.Blocks) };
        Assert.False(ReadinessCalculator.Compute(St((1, S.Open), (2, S.Done)), edges)[2]);
    }

    [Fact]
    public void NonReadinessLinks_AreIgnored()
    {
        var edges = new[] { new Edge(1, 2, "related"), new Edge(1, 2, "discovered-from") };
        Assert.False(ReadinessCalculator.Compute(St((1, S.Open), (2, S.Open)), edges)[2]);
    }

    [Fact]
    public void MixedTypeCycle_IsRefused()
    {
        var edges = new[] { new Edge(1, 2, LinkTypes.Blocks), new Edge(2, 3, LinkTypes.ParentChild) };
        // 3 waits-for 1 means 3 depends on 1, and 3 already depends on 2 depends on 1: no cycle.
        Assert.False(ReadinessCalculator.WouldCreateCycle(edges, new Edge(3, 1, LinkTypes.WaitsFor)));
        // 1 waits-for 3 means 1 depends on 3, which depends on 2, which depends on 1: cycle.
        Assert.True(ReadinessCalculator.WouldCreateCycle(edges, new Edge(1, 3, LinkTypes.WaitsFor)));
    }

    [Fact]
    public void LongChain_DoesNotOverflowStack()
    {
        var edges = Enumerable.Range(1, 20_000).Select(i => new Edge(i, i + 1, LinkTypes.Blocks)).ToArray();
        var st = Enumerable.Range(1, 20_001).ToDictionary(i => (long)i, _ => S.Open);
        st[1] = S.Done;
        var r = ReadinessCalculator.Compute(st, edges);
        Assert.False(r[2]);
        Assert.True(r[3]);
        Assert.True(r[20_001]);
    }

    [Fact]
    public void LegacyParentChildCycle_ThrowsInsteadOfLooping()
    {
        var edges = new[] { new Edge(1, 2, LinkTypes.ParentChild), new Edge(2, 1, LinkTypes.ParentChild) };
        Assert.Throws<LinkCycleException>(() => ReadinessCalculator.Compute(St((1, S.Open), (2, S.Open)), edges));
    }
}