using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Tests.Fixtures;

namespace AgentsHub.Memory.Tests;

public class EdgeCaseTests
{
    private static CardDocument Parse(string text)
    {
        return new CardParser().Parse(new CardSource("inline.md", text, false));
    }

    private static CutCard Cut(string text)
    {
        return new FactCutter().Cut(Parse(text));
    }

    public static TheoryData<string> Inputs()
    {
        return
        [
            "",
            "\n",
            "   \n\t\n",
            "a\rb\n",
            "Fact.\n**Why:**\nbecause the log.\n",
            "Fact.\n**Why:** \nbecause.\n**How to apply:**\t\nlater.\n",
            "**Why:**\norphan on two lines\n",
            "---\nname: x\n--- \nBody fact.\n\n---\nMore.\n",
            "---\nname: x\nBody fact.\n\n---\nMore.\n",
            "| a |\n|-|\n| 1 |\n| 2 |\n",
            "| a | b |\n--- | ---\n| 1 | 2 |\n",
            "```x``` is inline code\n# Heading\n",
            "   ```\n   code\n   ````\nafter\n",
            "- a\n\tb\n",
            "1. a\n   b\n  c\n",
            "\t- tab item\n- top\n    - four-space child\n",
            "- item\n  **How to apply:** do it.\n",
            "| a | b |\n|---|---|\n| 1 | 2 |\n**Why:** tables have reasons too.\n",
            "```\ncode\n```\n**Why:** so does code.\n",
            "\uFEFF---\nname: b\n---\nText.\n",
            "trailing spaces   \nnext line  \n",
            "* * *\n- - -\n___\n"
        ];
    }

    [Theory]
    [MemberData(nameof(Inputs))]
    public void EdgeInput_CoverageComplete_WrittenLinesAreTheFile(string text)
    {
        var cut = Cut(text);
        Assert.Empty(cut.Coverage.LostLines);
        var written = new List<string>();
        if (cut.Document.Frontmatter is { } fm)
            written.AddRange(fm.Raw.Split('\n'));
        var byOrdinal = cut.Facts.ToDictionary(f => f.Ordinal);
        foreach (var s in cut.Segments)
            written.AddRange(s.Kind == SegmentKind.Literal
                ? [s.Literal!]
                : Coverage.Written(byOrdinal[s.Fact!.Value], s.Kind));
        Assert.Equal(cut.Document.Lines, written);
        Assert.All(cut.Facts,
            f => Assert.Single(cut.Segments, s => s.Fact == f.Ordinal && s.Kind == SegmentKind.FactText));
    }

    [Theory]
    [MemberData(nameof(FixtureFiles.Cards), MemberType = typeof(FixtureFiles))]
    public void Fixture_EveryFactWrittenOnce(string name)
    {
        var cut = FixtureFiles.Cut(name);
        Assert.All(cut.Facts,
            f => Assert.Single(cut.Segments, s => s.Fact == f.Ordinal && s.Kind == SegmentKind.FactText));
    }

    [Fact]
    public void WhyOnItsOwnLine_ReasonOnTheNext()
    {
        var fact = Cut("Fact.\n**Why:**\nbecause the log.\n").Facts[0];
        Assert.Equal(("**Why:**", "\nbecause the log."), (fact.Layout.WhyLead, fact.Why));
        Assert.Equal([1, 2, 3], fact.SourceLines);
    }

    [Fact]
    public void FrontmatterClosedWithTrailingSpaces_IsClosed()
    {
        var doc = Parse("---\nname: x\n--- \nBody fact.\n\n---\nMore.\n");
        Assert.Equal(3, doc.Frontmatter!.LastLine);
        Assert.Equal("Body fact.", Cut("---\nname: x\n--- \nBody fact.\n\n---\nMore.\n").Facts[0].Text);
    }

    [Fact]
    public void FrontmatterWithAProseLine_IsBody_NoFactSwallowed()
    {
        var cut = Cut("---\nname: x\nBody fact.\n\n---\nMore.\n");
        Assert.Null(cut.Document.Frontmatter);
        Assert.Contains(cut.Facts, f => f.Text.Contains("Body fact.", StringComparison.Ordinal));
        Assert.Contains(cut.Facts, f => f.Text == "More.");
    }

    [Fact]
    public void Frontmatter_KeysInListMappings_PlainContinuation_QuotedPipe_DottedKey()
    {
        var fm = Parse(
                "---\nname: x\ndescription: first\n  second\nlinks:\n  - url: a\n    title: b\n'quoted key': 1\n2024: y\nmetadata.type: wrong\nmetadata:\n  type: '|'\n---\n")
            .Frontmatter!;
        Assert.Equal("first second", fm.Description);
        Assert.Equal("|", fm.Type);
        Assert.Equal(["links", "links.url", "links.title", "quoted key", "2024", "metadata.type"], fm.OtherKeys);
    }

    [Fact]
    public void Table_OneDashSeparator_AndSeparatorWithoutLeadingPipe()
    {
        var oneDash = Cut("| a |\n|-|\n| 1 |\n| 2 |\n").Facts;
        Assert.Equal(BlockKind.Table, Assert.Single(oneDash).Layout.Kind);
        Assert.False(oneDash[0].IsLong);
        var noPipe = Cut("| a | b |\n--- | ---\n| 1 | 2 |\n").Facts;
        Assert.Equal((BlockKind.Table, 3), (Assert.Single(noPipe).Layout.Kind, noPipe[0].SourceLines.Count));
    }

    [Fact]
    public void BacktickInfoWithBackticks_IsNotAFence()
    {
        var doc = Parse("```x``` is inline code\n# Heading\n");
        Assert.Equal([BlockKind.Paragraph, BlockKind.Heading], doc.Blocks.Select(b => b.Kind));
    }

    [Fact]
    public void IndentedFence_LongerClosingFence()
    {
        var doc = Parse("   ```\n   code\n   ````\nafter\n");
        Assert.Equal([BlockKind.Code, BlockKind.Paragraph], doc.Blocks.Select(b => b.Kind));
        Assert.Equal(3, doc.Blocks[0].LastLine);
    }

    [Fact]
    public void Tabs_CountToFourColumns_DepthFromTheListStack()
    {
        Assert.Equal("a\nb", Assert.Single(Cut("- a\n\tb\n").Facts).Text);
        var depths = Parse("\t- tab item\n- top\n    - four-space child\n").Blocks.Select(b => b.Depth);
        Assert.Equal([0, 0, 1], depths);
    }

    [Fact]
    public void HowInsideAListItem_AttachesToIt()
    {
        var fact = Assert.Single(Cut("- item\n  **How to apply:** do it.\n").Facts);
        Assert.Equal(("do it.", "  **How to apply:** "), (fact.HowToApply, fact.Layout.HowLead));
    }

    [Fact]
    public void WhyAfterTableOrCode_Attaches()
    {
        Assert.Equal("tables have reasons too.",
            Cut("| a | b |\n|---|---|\n| 1 | 2 |\n**Why:** tables have reasons too.\n").Facts[0].Why);
        Assert.Equal("so does code.", Cut("```\ncode\n```\n**Why:** so does code.\n").Facts[0].Why);
    }

    [Fact]
    public void LeadingBomInText_FlaggedNotInLines()
    {
        var doc = Parse("\uFEFF---\nname: b\n---\nText.\n");
        Assert.True(doc.HasBom);
        Assert.Equal("b", doc.Frontmatter!.Name);
    }
}

public class CoverageGuardTests
{
    private static CutCard Good(string name = "plain-lf.md")
    {
        return FixtureFiles.Cut(name);
    }

    [Fact]
    public void LinesWrittenPastTheEnd_Lost()
    {
        var good = Good();
        var segments = good.Segments.Append(new CardSegment(SegmentKind.Literal, null, "x")).ToList();
        Assert.Equal([good.Document.Lines.Count + 1], Coverage.Of(good.Document, good.Facts, segments).LostLines);
    }

    [Fact]
    public void FactNoSegmentWrites_ItsLinesLost()
    {
        var doc = new CardParser().Parse(new CardSource("x.md", "A.\n\nA.\n", false));
        var good = new FactCutter().Cut(doc);
        var segments =
            good.Segments.Select(s => s.Fact == 1 ? s with { Fact = 0 } : s).ToList();
        var report = Coverage.Of(doc, good.Facts, segments);
        Assert.Contains(3, report.LostLines);
        Assert.Contains(1, report.LostLines);
    }

    [Fact]
    public void WhySegmentOfAFactWithoutWhy_Lost()
    {
        var doc = new CardParser().Parse(new CardSource("x.md", "A.\n\n", false));
        var good = new FactCutter().Cut(doc);
        var segments = new List<CardSegment> { good.Segments[0], new(SegmentKind.FactWhy, 0, null) };
        Assert.False(Coverage.Of(doc, good.Facts, segments).IsComplete);
    }

    [Fact]
    public void FrontmatterRawNotItsLines_Lost()
    {
        var good = Good();
        var doc = good.Document with
        {
            Frontmatter = good.Document.Frontmatter! with { Raw = "---\nname: other\n---" }
        };
        Assert.Contains(2, Coverage.Of(doc, good.Facts, good.Segments).LostLines);
    }

    [Fact]
    public void WrongSourceLines_Lost()
    {
        var good = Good();
        var facts = good.Facts.Select(f => f.Ordinal == 1 ? f with { SourceLines = [99] } : f).ToList();
        Assert.Contains(13, Coverage.Of(good.Document, facts, good.Segments).LostLines);
    }
}