using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Tests.Fixtures;

namespace AgentsHub.Memory.Tests;

public class CoverageTests
{
    [Theory]
    [MemberData(nameof(FixtureFiles.Cards), MemberType = typeof(FixtureFiles))]
    public void Coverage_EveryLineOfEveryFixture_LandsSomewhere(string name)
    {
        var cut = FixtureFiles.Cut(name);
        Assert.Empty(cut.Coverage.LostLines);
        Assert.True(cut.Coverage.IsComplete);
        Assert.Equal(cut.Document.Lines.Count, cut.Coverage.Uses.Count);
        Assert.DoesNotContain(LineUse.Lost, cut.Coverage.Uses);
    }

    [Fact]
    public void Coverage_TellsFrontmatterFactAndLiteralApart()
    {
        var uses = FixtureFiles.Cut("why-how.md").Coverage.Uses;
        Assert.All(uses.Take(6), u => Assert.Equal(LineUse.Frontmatter, u));
        Assert.Equal([LineUse.Literal, LineUse.Fact, LineUse.Fact, LineUse.Fact, LineUse.Literal],
            uses.Skip(6).Take(5));
    }

    [Fact]
    public void Cutter_DropsALine_CoverageNamesIt()
    {
        var doc = FixtureFiles.Parse("why-how.md");
        var whyAt = new FactCutter().Cut(doc).Segments.ToList().FindIndex(s => s.Kind == SegmentKind.FactWhy);
        var bad = new SkippingCutter(whyAt).Cut(doc);
        Assert.False(bad.Coverage.IsComplete);
        Assert.Contains(9, bad.Coverage.LostLines);
        Assert.Equal(LineUse.Lost, bad.Coverage.Uses[8]);
    }

    [Fact]
    public void Cutter_DropsTheLastSegment_TheLastLineIsLost()
    {
        var doc = FixtureFiles.Parse("plain-lf.md");
        var bad = new SkippingCutter(new FactCutter().Cut(doc).Segments.Count - 1).Cut(doc);
        Assert.Equal([doc.Lines.Count], bad.Coverage.LostLines);
    }

    [Fact]
    public void FactTextAltered_CoverageNamesTheLine()
    {
        var good = FixtureFiles.Cut("plain-lf.md");
        var facts = good.Facts.Select(f => f.Ordinal == 0 ? f with { Text = f.Text.ToUpperInvariant() } : f).ToList();
        var report = Coverage.Of(good.Document, facts, good.Segments);
        Assert.Equal([10, 11], report.LostLines);
    }

    private sealed class SkippingCutter(int skip) : IFactCutter
    {
        public CutCard Cut(CardDocument document)
        {
            var good = new FactCutter().Cut(document);
            var segments = good.Segments.Where((_, i) => i != skip).ToList();
            return good with { Segments = segments, Coverage = Coverage.Of(document, good.Facts, segments) };
        }
    }
}