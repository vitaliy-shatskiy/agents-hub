using AgentsHub.Memory.Cards;

namespace AgentsHub.Memory.Tests;

public class MemoryIndexTests
{
    private static readonly MemoryIndexFormat Format = new();

    private static IndexDocument Parse(string text)
    {
        return Format.Parse(new CardSource("MEMORY.md", text, false));
    }

    [Fact]
    public void GroupedLine_ParsesEveryEntry()
    {
        var doc = Parse(
            "- [Kettle](kettle.md), [Coffee](coffee-machine.md) · [Printer](printer.md) — office kit, cleaning\n");
        var line = Assert.Single(doc.Lines);
        Assert.Equal(
            [
                new IndexEntry("Kettle", "kettle.md"), new IndexEntry("Coffee", "coffee-machine.md"),
                new IndexEntry("Printer", "printer.md")
            ],
            line.Entries);
        Assert.Equal("office kit, cleaning", line.Hook);
    }

    [Theory]
    [InlineData("- [A](a.md) / [B](sub/b.md) - hook", 2, "hook")]
    [InlineData("* [A](a.md)", 1, null)]
    [InlineData("  - [A](a.md): hook with [link](x.md)", 1, "hook with [link](x.md)")]
    [InlineData("- [A](a.md) ", 1, null)]
    [InlineData("- [A](a.md)—hook", 1, "hook")]
    [InlineData("- [A](a.md#s) – h", 1, "h")]
    [InlineData("- [A](A.MD) — upper", 1, "upper")]
    public void LineShapes_Parse(string raw, int entries, string? hook)
    {
        var line = Assert.Single(Parse(raw).Lines);
        Assert.Equal(entries, line.Entries.Count);
        Assert.Equal(hook, line.Hook);
        Assert.Equal(raw, line.Raw);
    }

    [Theory]
    [InlineData("- [Self-audit loop](a.md) ([history](a-DETAILS.md)) — nightly audit", "a.md|a-DETAILS.md",
        "nightly audit")]
    [InlineData("- [Weights](w.md) ([5h-limit profile](p.md), [cost split](c.md)) — output vs cache", "w.md|p.md|c.md",
        "output vs cache")]
    [InlineData("- [Hook host](h.md) ([stable, not optimal](s.md), [fix = jint route](j.md)) — C# host",
        "h.md|s.md|j.md", "C# host")]
    [InlineData("- [Bridge](b.md) ([details](d.md), [research](r.md), [quality](q.md)) — ports", "b.md|d.md|r.md|q.md",
        "ports")]
    [InlineData("- [A](a.md) ([B](b.md))", "a.md|b.md", null)]
    [InlineData("- [A](a.md) ( [B](b.md) · [C](c.md) ) - hook", "a.md|b.md|c.md", "hook")]
    [InlineData("- [A](a.md) ([B](b.md)), [C](c.md) — hook", "a.md|b.md|c.md", "hook")]
    [InlineData("- [Open threads (07.2026)](o.md) — old", "o.md", "old")]
    [InlineData("- [Stack](s.md) — SearXNG + LDR ([on demand](o.md))", "s.md|o.md",
        "SearXNG + LDR ([on demand](o.md))")]
    [InlineData("- [A](a.md) — hook ([x](x.md), [y](y.md)) and more", "a.md|x.md|y.md",
        "hook ([x](x.md), [y](y.md)) and more")]
    [InlineData("- [A](a.md) — hook (see [B](b.md))", "a.md", "hook (see [B](b.md))")]
    [InlineData("- [A](a.md) — hook [B](b.md)", "a.md", "hook [B](b.md)")]
    [InlineData("- [A](a.md) — hook `([B](b.md))`", "a.md", "hook `([B](b.md))`")]
    [InlineData("- [A](a.md) — ``x ([B](b.md)) y`` ([C](c.md))", "a.md|c.md", "``x ([B](b.md)) y`` ([C](c.md))")]
    [InlineData("- [A](a.md) — `x` ([B](b.md)) `y`", "a.md|b.md", "`x` ([B](b.md)) `y`")]
    public void ParenthesisedEntries_IndexTheirCards(string raw, string files, string? hook)
    {
        var line = Assert.Single(Parse(raw).Lines);
        Assert.Equal(files.Split('|'), line.Entries.Select(e => e.File));
        Assert.Equal(hook, line.Hook);
        Assert.Equal(raw, line.Raw);
        Assert.Equal(raw, Format.Render(Parse(raw)));
    }

    [Theory]
    [InlineData("# Memory")]
    [InlineData("- [A](a.md) (see [B](b.md)) — prose in the parenthesis")]
    [InlineData("- [A](a.md) ([B](b.md) — unclosed")]
    [InlineData("- [A](a.md) ([B](https://x.org/b.md)) — a URL")]
    [InlineData("- [A](a.md) () — empty")]
    [InlineData("")]
    [InlineData("Some prose with [A](a.md) in it.")]
    [InlineData("- [Site](https://example.org) — not a card")]
    [InlineData("- plain item")]
    [InlineData("- [Guide](https://x.org/g.md) — ext")]
    [InlineData("- [](a.md) — no title")]
    [InlineData("- [A](C:\\x.md)")]
    [InlineData("- [A](/abs/x.md)")]
    [InlineData("- ![x](y.md)")]
    [InlineData("- [a [b] c](x.md)")]
    [InlineData("- [A](a.md)and[B](b.md)")]
    public void UnparsedLine_KeptRaw(string raw)
    {
        var line = Assert.Single(Parse(raw).Lines);
        Assert.Empty(line.Entries);
        Assert.Null(line.Hook);
        Assert.Equal(raw, line.Raw);
    }

    [Theory]
    [InlineData("# Memory\n\n- [A](a.md) — one\n- [B](b.md), [C](c.md) — two\nloose text\n")]
    [InlineData("# Memory\r\n- [A](a.md) — one\r\n")]
    [InlineData("- [A](a.md) — no final newline")]
    [InlineData("- [A](a.md)  —   odd   spacing   \n\n\n")]
    [InlineData("# Memory\n- [A](a.md) ([details](b.md)) — one\n- [C](c.md) ([x](d.md), [y](e.md)) — two\n")]
    [InlineData("# Memory\r\n- [A](a.md) ([details](b.md)) — one\r\n- [C](c.md) (see [D](d.md)) — kept raw\r\n")]
    public void Index_RoundTripsByteIdentical(string text)
    {
        var doc = Parse(text);
        Assert.Equal(text, Format.Render(doc));
        Assert.True(new RoundTripCheck().Compare("MEMORY.md", text, false, Format.Render(doc)).Equal);
    }

    [Fact]
    public void Anchor_DroppedFromTheFile()
    {
        Assert.Equal("a.md", Assert.Single(Assert.Single(Parse("- [A](a.md#part) — x").Lines).Entries).File);
    }

    [Fact]
    public void FencedLines_KeptRaw()
    {
        var doc = Parse("```\n- [A](a.md) — in code\n```\n- [B](b.md) — real\n");
        Assert.Equal([0, 0, 0, 1], doc.Lines.Select(l => l.Entries.Count));
    }

    [Fact]
    public void Bom_ParsedAndWritten()
    {
        var doc = Parse("\uFEFF- [A](a.md) — one\n");
        Assert.True(doc.HasBom);
        Assert.Single(doc.Lines[0].Entries);
        Assert.Equal("\uFEFF- [A](a.md) — one\n", Format.Render(doc));
    }

    [Fact]
    public void MixedIndex_ReportedNotNormalised()
    {
        const string text = "# Memory\r\n- [A](a.md) — one\n";
        var d = new RoundTripCheck().Compare("MEMORY.md", text, false, Format.Render(Parse(text))).Difference!;
        Assert.Equal(("line ending", 1), (d.Reason, d.Line));
    }

    [Fact]
    public void Index_LineNumbersFromOne()
    {
        var doc = Parse("# Memory\n- [A](a.md) — one\n");
        Assert.Equal([1, 2], doc.Lines.Select(l => l.Line));
    }
}