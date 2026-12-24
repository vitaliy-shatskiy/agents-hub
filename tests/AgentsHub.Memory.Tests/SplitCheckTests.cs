using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Tests.Fixtures;

namespace AgentsHub.Memory.Tests;

/// <summary>A stand-in for the local model's split proposals: a new piece starts after a line ending in a full stop and never grows past three lines.</summary>
public sealed class DeterministicSplitter : IFactSplitter
{
    public Task<IReadOnlyList<int>> SplitPointsAsync(string text, CancellationToken ct)
    {
        var lines = text.Split('\n');
        var points = new List<int>();
        var start = 0;
        for (var i = 1; i < lines.Length; i++)
            if (lines[i - 1].EndsWith('.') || i - start == 3)
            {
                points.Add(i + 1);
                start = i;
            }

        return Task.FromResult<IReadOnlyList<int>>(points);
    }
}

public class SplitCheckTests
{
    private static CutFact LongParagraph => FixtureFiles.Cut("long-fact.md").Facts[0];

    private static CutFact LongItem => FixtureFiles.Cut("long-fact.md").Facts[1];

    [Fact]
    public void GoodProposal_Accepted()
    {
        var pieces = SplitCheck.Apply(LongParagraph, [4])!;
        Assert.Equal(2, pieces.Count);
        Assert.Equal(
            "This paragraph runs over six lines on purpose.\nIt describes a process in several steps.\nFirst the box is opened.",
            pieces[0].Text);
        Assert.Equal([8, 9, 10], pieces[0].SourceLines);
        Assert.Equal([11, 12, 13], pieces[1].SourceLines);
        Assert.Equal([0, 1], pieces.Select(p => p.Ordinal));
        Assert.All(pieces, p => Assert.False(p.IsLong));
        Assert.Equal(LongParagraph.Text, string.Join('\n', pieces.Select(p => p.Text)));
    }

    [Fact]
    public void GoodProposal_LaterPiecesLeadWithTheContinuation()
    {
        var pieces = SplitCheck.Apply(LongItem, [3])!;
        Assert.Equal(("- ", "  "), (pieces[0].Layout.Lead, pieces[0].Layout.Continuation));
        Assert.Equal(("  ", "  "), (pieces[1].Layout.Lead, pieces[1].Layout.Continuation));
    }

    [Fact]
    public void WhyAndHow_StayWithTheLastPiece()
    {
        var fact = LongParagraph with
        {
            Why = "because.",
            Layout = LongParagraph.Layout with { WhyLead = "**Why:** " },
            SourceLines = [8, 9, 10, 11, 12, 13, 14]
        };
        var pieces = SplitCheck.Apply(fact, [4])!;
        Assert.Equal((null, null), (pieces[0].Why, pieces[0].Layout.WhyLead));
        Assert.Equal(("because.", "**Why:** "), (pieces[1].Why, pieces[1].Layout.WhyLead));
        Assert.Equal([11, 12, 13, 14], pieces[1].SourceLines);
    }

    [Fact]
    public async Task DeterministicSplitter_ProposalPassesTheCheck()
    {
        var points =
            await new DeterministicSplitter().SplitPointsAsync(LongParagraph.Text,
                TestContext.Current.CancellationToken);
        var pieces = SplitCheck.Apply(LongParagraph, points);
        Assert.NotNull(pieces);
        Assert.All(pieces, p => Assert.InRange(p.Text.Split('\n').Length, 1, 3));
    }

    [Fact]
    public void EmptyProposal_KeepsWhole()
    {
        var fact = LongParagraph;
        Assert.Same(fact, Assert.Single(SplitCheck.Apply(fact, [])!));
    }

    [Fact]
    public void PieceOver3Lines_Refused()
    {
        Assert.Null(SplitCheck.Apply(LongParagraph, [5]));
        Assert.Null(SplitCheck.Apply(LongItem, [2]));
    }

    [Theory]
    [InlineData(new[] { 4, 2 })]
    [InlineData(new[] { 4, 4 })]
    [InlineData(new[] { 1, 4 })]
    [InlineData(new[] { 4, 9 })]
    [InlineData(new[] { 0, 4 })]
    public void ProposalOutOfOrderOrRange_Refused(int[] starts)
    {
        Assert.Null(SplitCheck.Apply(LongParagraph, starts));
    }

    [Fact]
    public void ProposalThatChangesText_Refused()
    {
        const string text = "First line. \nSecond line.";
        Assert.True(SplitCheck.Accepts(text, ["First line. ", "Second line."]));
        Assert.False(SplitCheck.Accepts(text, ["First line.", "Second line."]));
        Assert.False(SplitCheck.Accepts(text, ["first line. ", "Second line."]));
        Assert.False(SplitCheck.Accepts(text, ["First line. ", "Second  line."]));
        Assert.False(SplitCheck.Accepts(text, []));
    }

    [Fact]
    public void TableOrCode_NeverSplit()
    {
        var table = FixtureFiles.Cut("table-with-brackets.md").Facts[0];
        var code = FixtureFiles.Cut("code-with-markers.md").Facts[1];
        Assert.Null(SplitCheck.Apply(table, [3]));
        Assert.Null(SplitCheck.Apply(code, [4]));
        Assert.Null(SplitCheck.Apply(FixtureFiles.Cut("why-how.md").Facts[3], []));
    }
}