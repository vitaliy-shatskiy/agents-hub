using AgentsHub.Graph;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Import;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class EmptyFactTransitionTests
{
    private const string Bare =
        "---\nname: bare-how\ndescription: d\nmetadata:\n  type: feedback\n---\n\n## Rule\n\n**Why:** r.\n\n**How to apply:**\n- a\n- b\n";

    private const string BareLine = "**How to apply:**";
    private static readonly CancellationToken None = CancellationToken.None;

    private static async Task<BackFlowHost> SeededAsync(bool flipped)
    {
        var h = await BackFlowHost.CreateAsync(new Dictionary<string, string>
        { ["bare-how.md"] = Bare, ["MEMORY.md"] = "# Memory\n\n- [Bare](bare-how.md) — bare\n" });
        var old = new MemoryImporter(h.Db.Writer, h.Db.Reader, h.Ubt, new GraphService(h.Db.Writer, h.Db.Reader, h.Ubt),
            WorkTermMatcher.None,
            [new TaskIdParser(), new PathParser(), new CommitParser(), new CardLinkParser()], new OldCutter());
        var r = await old.ImportAsync(h.Options, ChangeContext.Owner, None);
        Assert.Empty(r.CoverageFailures);
        Assert.Empty(r.RoundTripFailures);
        Assert.Equal(["r.", "", "a", "b"], (await h.FactsAsync("bare-how.md")).Select(x => x.Text));
        if (flipped)
            await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        return h;
    }

    [Fact]
    public async Task UnchangedFile_ImportRemovesTheEmptyFact_KeepsTheOthersIds_WritesNoCardFile()
    {
        await using var h = await SeededAsync(false);
        var before = await h.FactsAsync("bare-how.md");
        var path = h.PathOf("bare-how.md");
        var (bytes, stamp) = (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
        var r = await h.ImportAsync();
        Assert.Empty(r.CoverageFailures);
        Assert.Empty(r.RoundTripFailures);
        Assert.Empty(r.Conflicts);
        var after = await h.FactsAsync("bare-how.md");
        Assert.Equal(["r.", "a", "b"], after.Select(x => x.Text));
        Assert.Equal(before.Where(x => x.Text.Length > 0).Select(x => x.Id), after.Select(x => x.Id));
        var empty = await h.ReadAsync(db => db.Facts.Where(f => f.Text == "").SingleAsync());
        Assert.NotNull(empty.RetireReason);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        Assert.Empty(h.StrayFiles());
        Assert.Equal(File.ReadAllText(path), await h.RenderAsync("bare-how.md"));
        var rows = await h.LogCountAsync();
        await h.ImportAsync();
        Assert.Equal(rows, await h.LogCountAsync());
    }

    [Fact]
    public async Task FlippedCard_ImportOfTheUnchangedFile_NoConflict_ThenAHubWriteSucceeds()
    {
        await using var h = await SeededAsync(true);
        var path = h.PathOf("bare-how.md");
        var (bytes, stamp) = (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
        var a = (await h.FactsAsync("bare-how.md")).Single(x => x.Text == "a").Id;
        var r = await h.ImportAsync();
        Assert.Empty(r.Conflicts);
        Assert.Equal(0, await h.ReadAsync(db => db.Conflicts.CountAsync()));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        Assert.Equal(["r.", "a", "b"], (await h.FactsAsync("bare-how.md")).Select(x => x.Text));

        var next = await h.UpdateAsync(a, "a, changed");
        Assert.Empty(await h.Directories.WriteCardsAsync(next.Cards, ChangeContext.Hub, None));
        Assert.Equal(Bare.Replace("- a\n", "- a, changed\n", StringComparison.Ordinal), File.ReadAllText(path));
        Assert.Equal(0, await h.ReadAsync(db => db.Conflicts.CountAsync()));
    }

    /// <summary>The cutter as it was: a bare reason line with nothing after its lead is a fact of its own with no text.</summary>
    private sealed class OldCutter : IFactCutter
    {
        public CutCard Cut(CardDocument document)
        {
            var good = new FactCutter().Cut(document);
            var at = document.Lines.ToList().IndexOf(BareLine);
            var slot = good.Segments.ToList().FindIndex(s => s.Kind == SegmentKind.Literal && s.Literal == BareLine);
            if (at < 0 || slot < 0)
                return good;
            var segments = good.Segments.ToList();
            segments[slot] = new CardSegment(SegmentKind.FactText, -1, null);
            var renumbered = new Dictionary<int, int>();
            foreach (var s in segments.Where(s => s.Kind == SegmentKind.FactText))
                renumbered[s.Fact!.Value] = renumbered.Count;
            var facts = good.Facts.Select(f => f with { Ordinal = renumbered[f.Ordinal] })
                .Append(new CutFact(renumbered[-1], "", null, null, new FactLayout(BlockKind.HowToApply, BareLine, ""),
                    [at + 1], false))
                .OrderBy(f => f.Ordinal).ToList();
            segments =
            [
                .. segments.Select(s =>
                    s.Fact is { } o ? s with { Fact = renumbered.TryGetValue(o, out var n) ? n : o } : s)
            ];
            return new CutCard(document, facts, segments, Coverage.Of(document, facts, segments));
        }
    }
}