using AgentsHub.Memory.Cards;

namespace AgentsHub.Memory.Tests;

public class RenderTests
{
    private static readonly CardRenderer Renderer = new();

    private static CardSegment Text(int fact)
    {
        return new CardSegment(SegmentKind.FactText, fact, null);
    }

    private static CardSegment Lit(string text)
    {
        return new CardSegment(SegmentKind.Literal, null, text);
    }

    private static RenderCard Card(IReadOnlyList<RenderFact> facts, IReadOnlyList<CardSegment> segments,
        LineEnding ending = LineEnding.Lf,
        bool endsWithNewline = true, string? frontmatter = null)
    {
        return new RenderCard(frontmatter, facts, segments, ending, endsWithNewline);
    }

    [Fact]
    public void Paragraph_ListItem_WithLeadsAndContinuation()
    {
        var facts = new[]
        {
            new RenderFact("First line.\nSecond line.", null, null, new FactLayout(BlockKind.Paragraph, "", "")),
            new RenderFact("An item\nwrapped under it.", null, null,
                new FactLayout(BlockKind.ListItem, "  1. ", "     ")),
            new RenderFact("raw\n  kept", null, null, new FactLayout(BlockKind.Paragraph, "    ", ""))
        };
        var text = Renderer.Render(Card(facts, [Text(0), Lit(""), Text(1), Text(2)]));
        Assert.Equal("First line.\nSecond line.\n\n  1. An item\n     wrapped under it.\n    raw\n  kept\n", text);
    }

    [Fact]
    public void WhyHow_WrittenWithTheirLeads()
    {
        var fact = new RenderFact("Do it.", "because.", "always.",
            new FactLayout(BlockKind.ListItem, "- ", "  ", "  **Why:**  ", "  **How to apply:** "));
        var segments = new[]
        {
            Text(0), new CardSegment(SegmentKind.FactWhy, 0, null), Lit(""),
            new CardSegment(SegmentKind.FactHow, 0, null)
        };
        Assert.Equal("- Do it.\n  **Why:**  because.\n\n  **How to apply:** always.\n",
            Renderer.Render(Card([fact], segments)));
    }

    [Fact]
    public void Literals_InPlace()
    {
        var fact = new RenderFact("Body.", null, null, new FactLayout(BlockKind.Paragraph, "", ""));
        var text = Renderer.Render(Card([fact], [Lit("# Title"), Lit(""), Text(0), Lit("---"), Lit("   ")],
            frontmatter: "---\nname: x\n---"));
        Assert.Equal("---\nname: x\n---\n# Title\n\nBody.\n---\n   \n", text);
    }

    [Fact]
    public void CrLf_Kept()
    {
        var fact = new RenderFact("One.\nTwo.", null, null, new FactLayout(BlockKind.Paragraph, "", ""));
        Assert.Equal("---\r\na: b\r\n---\r\nOne.\r\nTwo.\r\n",
            Renderer.Render(Card([fact], [Text(0)], LineEnding.CrLf, frontmatter: "---\na: b\n---")));
    }

    [Fact]
    public void NoFinalNewline_Kept()
    {
        var fact = new RenderFact("Last.", null, null, new FactLayout(BlockKind.Paragraph, "", ""));
        Assert.Equal("Last.", Renderer.Render(Card([fact], [Text(0)], endsWithNewline: false)));
        Assert.Equal("", Renderer.Render(Card([], [Lit("")], endsWithNewline: false)));
    }

    [Fact]
    public void Bom_Written()
    {
        var fact = new RenderFact("A.", null, null, new FactLayout(BlockKind.Paragraph, "", ""));
        Assert.Equal("\uFEFFA.\n", Renderer.Render(Card([fact], [Text(0)]) with { HasBom = true }));
    }

    [Fact]
    public void MissingField_WritesNothing_AsCoverageSays()
    {
        var fact = new RenderFact("A.", null, null, new FactLayout(BlockKind.Paragraph, "", "", "**Why:** "));
        Assert.Equal("A.\n", Renderer.Render(Card([fact], [Text(0), new CardSegment(SegmentKind.FactWhy, 0, null)])));
    }

    [Fact]
    public void SegmentNamingAMissingFact_Throws()
    {
        Assert.Throws<ArgumentException>(() => Renderer.Render(Card([], [Text(0)])));
    }

    [Fact]
    public void Mixed_WrittenWithLf()
    {
        var fact = new RenderFact("One.\nTwo.", null, null, new FactLayout(BlockKind.Paragraph, "", ""));
        Assert.Equal("One.\nTwo.\n", Renderer.Render(Card([fact], [Text(0)], LineEnding.Mixed)));
    }

    [Fact]
    public void Segments_WriteFactsInSegmentOrder()
    {
        var facts = new[]
        {
            new RenderFact("zero", null, null, new FactLayout(BlockKind.Paragraph, "", "")),
            new RenderFact("one", null, null, new FactLayout(BlockKind.Paragraph, "", ""))
        };
        Assert.Equal("one\nzero\n", Renderer.Render(Card(facts, [Text(1), Text(0)])));
    }
}