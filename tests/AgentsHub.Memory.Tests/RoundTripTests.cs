using System.Text;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Tests.Fixtures;

namespace AgentsHub.Memory.Tests;

public class RoundTripTests
{
    private static RoundTripResult Run(string name, string text, bool hasBom)
    {
        return CardRoundTrip.Run(name, text, hasBom, new CardParser(), new FactCutter(), new CardRenderer(),
            new RoundTripCheck());
    }

    private static RoundTripResult RunFixture(string name)
    {
        var source = FixtureFiles.Source(name);
        return Run(name, source.Text, source.HasBom);
    }

    [Theory]
    [MemberData(nameof(FixtureFiles.Cards), MemberType = typeof(FixtureFiles))]
    public void RoundTrip_EveryFixture_ByteIdentical(string name)
    {
        if (name == "mixed-endings.md")
            return; // asserted by MixedLineEndings_ReportedNotNormalised
        var result = RunFixture(name);
        Assert.Null(result.Difference);
        Assert.True(result.Equal);

        var cut = FixtureFiles.Cut(name);
        var rendered = new CardRenderer().Render(CardRenderer.From(cut));
        Assert.Equal(FixtureFiles.Bytes(name), new UTF8Encoding(false).GetBytes(rendered));
        Assert.True(CardRoundTrip.Run(name, FixtureFiles.Bytes(name), new CardParser(), new FactCutter(),
            new CardRenderer(), new RoundTripCheck()).Equal);
    }

    [Theory]
    [MemberData(nameof(EdgeCaseTests.Inputs), MemberType = typeof(EdgeCaseTests))]
    public void RoundTrip_EveryEdgeInput_Identical(string text)
    {
        Assert.Null(Run("edge.md", text, false).Difference);
    }

    [Fact]
    public void MixedLineEndings_ReportedNotNormalised()
    {
        var result = RunFixture("mixed-endings.md");
        Assert.False(result.Equal);
        var d = result.Difference!;
        Assert.Equal("line ending", d.Reason);
        Assert.Equal(8, d.Line);
        Assert.Equal("This line ends with LF.\\r\\n", d.Expected);
        Assert.Equal("This line ends with LF.\\n", d.Actual);
    }

    [Fact]
    public void Bom_RoundTrips()
    {
        Assert.True(RunFixture("bom.md").Equal);
        var source = FixtureFiles.Source("bom.md");
        var lost = new RoundTripCheck().Compare("bom.md", source.Text, true, source.Text);
        Assert.Equal(("bom", 1), (lost.Difference!.Reason, lost.Difference.Line));
    }

    [Fact]
    public void MissingFinalNewline_Reproduced()
    {
        Assert.True(RunFixture("no-final-newline.md").Equal);
        var check = new RoundTripCheck();
        var added = check.Compare("x.md", "a\nb", false, "a\nb\n");
        Assert.Equal(("final newline", 2), (added.Difference!.Reason, added.Difference.Line));
        Assert.Equal(("b", "b\\n"), (added.Difference.Expected, added.Difference.Actual));
        var dropped = check.Compare("x.md", "a\nb\n", false, "a\nb");
        Assert.Equal("final newline", dropped.Difference!.Reason);
    }

    [Fact]
    public void Check_NothingNormalised()
    {
        var check = new RoundTripCheck();
        Assert.Equal("text", check.Compare("x.md", "a \nb\n", false, "a\nb\n").Difference!.Reason);
        Assert.Equal("text", check.Compare("x.md", "a\nb\n", false, "a\nB\n").Difference!.Reason);
        Assert.Equal("text",
            check.Compare("x.md", "a\n", false, "a\nb\n").Difference!.Reason);
        Assert.Equal("line ending", check.Compare("x.md", "a\r\nb\n", false, "a\nb\n").Difference!.Reason);
        var nfd = check.Compare("x.md", "caf\u00E9\n", false, "cafe\u0301\n").Difference!;
        Assert.Equal(("text", "caf\u00E9\\n", "cafe\\u0301\\n"), (nfd.Reason, nfd.Expected, nfd.Actual));
    }

    [Theory]
    [InlineData("a\r\nb\r\n", "a\r\nb", 2, "final newline")]
    [InlineData("a\r\nb", "a\r\nb\r\n", 2, "final newline")]
    [InlineData("a\n", "a\n\n", 2, "text")]
    [InlineData("a\n\n", "a\n", 2, "text")]
    [InlineData("a\r\r\n", "a\r\n", 1, "text")]
    [InlineData("a\r", "a", 1, "text")]
    [InlineData("a\r\nb\n", "a\nb\n", 1, "line ending")]
    [InlineData("", "\n", 1, "final newline")]
    public void Check_ReasonAndLine(string source, string rendered, int line, string reason)
    {
        var d = new RoundTripCheck().Compare("x.md", source, false, rendered).Difference!;
        Assert.Equal((line, reason), (d.Line, d.Reason));
    }

    [Fact]
    public void EmptyAndBomOnlyFiles_RoundTrip()
    {
        Assert.True(Run("empty.md", "", false).Equal);
        Assert.True(CardRoundTrip.Run("bom-only.md", [0xEF, 0xBB, 0xBF], new CardParser(), new FactCutter(),
            new CardRenderer(), new RoundTripCheck()).Equal);
    }

    [Fact]
    public void InvalidUtf8_IsAnEncodingDifference()
    {
        var r = CardRoundTrip.Run("bad.md", [(byte)'a', 0xFF, (byte)'\n'], new CardParser(), new FactCutter(),
            new CardRenderer(), new RoundTripCheck());
        Assert.Equal("encoding", r.Difference!.Reason);
    }

    [Fact]
    public void IncompleteCoverage_IsACoverageDifference()
    {
        var source = FixtureFiles.Source("plain-lf.md");
        var r = CardRoundTrip.Run("plain-lf.md", source.Text, false, new CardParser(), new DroppingCutter(),
            new CardRenderer(), new RoundTripCheck());
        Assert.Equal(("coverage", 17), (r.Difference!.Reason, r.Difference.Line));
    }

    [Fact]
    public void Show_EscapesInvisibleCharacters_CutsOnACharacterBoundary()
    {
        var d = new RoundTripCheck().Compare("x.md", "a\u00A0b\u200B\n", false, "a b\n").Difference!;
        Assert.Equal("a\\u00A0b\\u200B\\n", d.Expected);
        var emoji = string.Concat(Enumerable.Repeat("\U0001F600", 80));
        var cut = new RoundTripCheck().Compare("x.md", emoji, false, "").Difference!.Expected;
        Assert.False(char.IsHighSurrogate(cut[^4]));
        Assert.EndsWith("...", cut, StringComparison.Ordinal);
    }

    [Fact]
    public void Difference_EscapedAndCut()
    {
        var d = new RoundTripCheck().Compare("x.md", new string('a', 200) + "\t\n", false, "b\n").Difference!;
        Assert.Equal(120, d.Expected.Length);
        Assert.EndsWith("...", d.Expected, StringComparison.Ordinal);
        Assert.Equal("x.md", d.Path);
    }

    [Fact]
    public void Big247k_RoundTripsInLinearTime()
    {
        var source = FixtureFiles.Source("big-247k.md");
        Assert.True(FixtureFiles.Bytes("big-247k.md").Length >= 247 * 1024);
        Assert.True(Run("big-247k.md", source.Text, source.HasBom)
            .Equal); // also warms up every code path the card takes
        // no wall clock: allocated bytes count the work, for the whole card against its first sixteenth; linear work is about 16 times the slice, quadratic about 256 times
        var lines = source.Text.Split('\n');
        var slice = string.Join('\n', lines.Take(lines.Length / 16)) + "\n";
        Assert.True(Run("slice.md", slice, source.HasBom).Equal);
        var (whole, part) = (Allocated(source.Text), Allocated(slice));
        Assert.True(whole < part * 40, $"the whole card allocated {whole} bytes, a sixteenth of it {part}");

        long Allocated(string text)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            Run("big-247k.md", text, source.HasBom);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    [Fact]
    public void AlteredFact_RoundTripNamesTheLine()
    {
        var cut = FixtureFiles.Cut("plain-lf.md");
        var card = CardRenderer.From(cut);
        var changed = card with
        {
            Facts = card.Facts.Select((f, i) => i == 1 ? f with { Text = "Descale every Monday." } : f).ToList()
        };
        var source = FixtureFiles.Source("plain-lf.md");
        var d = new RoundTripCheck().Compare("plain-lf.md", source.Text, false, new CardRenderer().Render(changed))
            .Difference!;
        Assert.Equal((13, "text"), (d.Line, d.Reason));
    }

    private sealed class DroppingCutter : IFactCutter
    {
        public CutCard Cut(CardDocument document)
        {
            var good = new FactCutter().Cut(document);
            var segments = good.Segments.Take(good.Segments.Count - 1).ToList();
            return good with { Segments = segments, Coverage = Coverage.Of(document, good.Facts, segments) };
        }
    }
}