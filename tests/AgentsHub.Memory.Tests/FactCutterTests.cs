using System.Text.Json;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Tests.Fixtures;

namespace AgentsHub.Memory.Tests;

public class FactCutterTests
{
    private static CutCard CutText(string text)
    {
        return new FactCutter().Cut(new CardParser().Parse(new CardSource("inline.md", text, false)));
    }

    [Fact]
    public void Paragraph_ListItem_Table_Code_OneFactEach()
    {
        var code = FixtureFiles.Cut("code-with-markers.md");
        Assert.Equal([BlockKind.Paragraph, BlockKind.Code, BlockKind.Code, BlockKind.Paragraph],
            code.Facts.Select(f => f.Layout.Kind));
        Assert.StartsWith("```powershell\n# not a heading\n---\n", code.Facts[1].Text, StringComparison.Ordinal);
        Assert.Equal(Enumerable.Range(10, 8), code.Facts[1].SourceLines);
        Assert.Null(code.Facts[1].Why);

        var table = FixtureFiles.Cut("table-with-brackets.md");
        Assert.Equal([BlockKind.Table, BlockKind.Paragraph], table.Facts.Select(f => f.Layout.Kind));
        Assert.Equal(5, table.Facts[0].Text.Split('\n').Length);

        var plain = FixtureFiles.Cut("plain-lf.md");
        Assert.Equal(
            [
                "The kettle on the third floor is descaled with citric acid, two spoons per litre.\nBoil once, leave for twenty minutes, rinse twice.",
                "Descale every second Monday.",
                "Never use vinegar: the lid seal swells.\nIt stays sticky for a week after.",
                "See also [[coffee-machine-cleaning]]."
            ],
            plain.Facts.Select(f => f.Text));
        Assert.Equal(("- ", "  "), (plain.Facts[2].Layout.Lead, plain.Facts[2].Layout.Continuation));
        Assert.Equal(Enumerable.Range(0, 4), plain.Facts.Select(f => f.Ordinal));
    }

    [Fact]
    public void WhyHow_AttachToPreviousFact()
    {
        var cut = FixtureFiles.Cut("why-how.md");
        var first = cut.Facts[0];
        Assert.Equal("Commit subjects describe the diff, not the intent.", first.Text);
        Assert.Equal("reviewers read the log, not the ticket.", first.Why);
        Assert.Equal("start with a lowercase area prefix.", first.HowToApply);
        Assert.Equal(("**Why:** ", "**How to apply:** "), (first.Layout.WhyLead, first.Layout.HowLead));
        Assert.Equal([8, 9, 10], first.SourceLines);

        var item = cut.Facts[1];
        Assert.Equal(("Keep subjects under 72 characters.", "the log view cuts them."), (item.Text, item.Why));
        Assert.Equal("  **Why:** ", item.Layout.WhyLead);

        var separated = cut.Facts[2];
        Assert.Equal(("Never amend a pushed commit.", "a force-push rewrites history others hold."),
            (separated.Text, separated.Why));
        Assert.Equal([15, 17], separated.SourceLines);
    }

    [Fact]
    public void OrphanWhy_BecomesOwnFact()
    {
        var orphan = FixtureFiles.Cut("why-how.md").Facts[3];
        Assert.Equal(BlockKind.Why, orphan.Layout.Kind);
        Assert.Equal("an orphan reason with no fact before it in its section.", orphan.Text);
        Assert.Equal("**Why:** ", orphan.Layout.Lead);
        Assert.Null(orphan.Why);

        var afterHeading = CutText("A fact.\n\n## Heading\n**How to apply:** do it.\n");
        Assert.Null(afterHeading.Facts[0].HowToApply);
        Assert.Equal((BlockKind.HowToApply, "do it."), (afterHeading.Facts[1].Layout.Kind, afterHeading.Facts[1].Text));

        var afterRule = CutText("A fact.\n\n***\n**Why:** because.\n");
        Assert.Null(afterRule.Facts[0].Why);
        Assert.Equal(BlockKind.Why, afterRule.Facts[1].Layout.Kind);

        var first = CutText("**Why:** nothing before it.\n");
        Assert.Equal(BlockKind.Why, Assert.Single(first.Facts).Layout.Kind);
    }

    [Theory]
    [InlineData("why-after-list-lf.md")]
    [InlineData("why-after-list-crlf.md")]
    public void WhyHowAfterAList_BlankLine_OwnFacts_UnderABullet_TheBullets(string name)
    {
        var cut = FixtureFiles.Cut(name);
        Assert.Equal(
            [
                BlockKind.ListItem, BlockKind.ListItem, BlockKind.Why, BlockKind.HowToApply, BlockKind.ListItem,
                BlockKind.ListItem
            ],
            cut.Facts.Select(f => f.Layout.Kind));
        Assert.Equal(("Keep the branch list short.", "stale branches hide the live ones.", "  **Why:** "),
            (cut.Facts[0].Text, cut.Facts[0].Why, cut.Facts[0].Layout.WhyLead));
        Assert.Equal(("Delete merged branches.", null, null),
            (cut.Facts[1].Text, cut.Facts[1].Why, cut.Facts[1].HowToApply));
        Assert.Equal([10], cut.Facts[1].SourceLines);
        Assert.Equal(("the whole list keeps the remote readable.", "**Why:** ", (string?)null),
            (cut.Facts[2].Text, cut.Facts[2].Layout.Lead, cut.Facts[2].Why));
        Assert.Equal(("prune after every merge.", "**How to apply:** "), (cut.Facts[3].Text, cut.Facts[3].Layout.Lead));
        Assert.Equal([12], cut.Facts[2].SourceLines);
        Assert.Equal([13], cut.Facts[3].SourceLines);
        Assert.Equal("an indented paragraph after a blank line is still the item's.", cut.Facts[4].Why);
        Assert.Equal([15, 17], cut.Facts[4].SourceLines);
        Assert.Equal("a line with no blank before it stays the bullet's.", cut.Facts[5].Why);
    }

    [Theory]
    [InlineData("- item\n\n**Why:** r.\n", "own")]
    [InlineData("- item\n\n **Why:** r.\n", "own")]
    [InlineData("- item\n\n  **Why:** r.\n", "item")]
    [InlineData("- item\n\n\n**How to apply:** r.\n", "own")]
    [InlineData("- item\n**Why:** r.\n", "item")]
    [InlineData("- item\n  **Why:** r.\n", "item")]
    [InlineData("1. item\n\n  **Why:** r.\n", "own")]
    [InlineData("1. item\n\n   **Why:** r.\n", "item")]
    [InlineData("Paragraph.\n\n**Why:** r.\n",
        "Paragraph.")]
    [InlineData("- item\r\n\r\n**Why:** r.\r\n", "own")]
    [InlineData("- a\n\n  second para of a\n\n**Why:** r.\n", "own")]
    [InlineData("- a\n  - b\n\n  **Why:** r.\n", "a")]
    [InlineData("- a\n  - b\n\n    **Why:** r.\n", "b")]
    [InlineData("- a\n\n  second para of a\n\n  **Why:** r.\n", "a")]
    [InlineData("- a\n  - b\n**Why:** r.\n", "b")]
    [InlineData("- a\n\nPara.\n\n**Why:** r.\n", "Para.")]
    [InlineData("- a\n\n## H\n\n**Why:** r.\n", "own")]
    public void WhyHowAfterAListItem_LandsInTheRightFact(string text, string holder)
    {
        var cut = CutText(text);
        var own = cut.Facts.Where(f => f.Layout.Kind is BlockKind.Why or BlockKind.HowToApply).ToList();
        var holders = cut.Facts.Where(f => f.Why == "r." || f.HowToApply == "r.").Select(f => f.Text).ToList();
        if (holder == "own")
        {
            Assert.Equal("r.", Assert.Single(own).Text);
            Assert.Empty(holders);
        }
        else
        {
            Assert.Empty(own);
            Assert.Equal(holder, Assert.Single(holders));
        }

        Assert.True(cut.Coverage.IsComplete);
        Assert.Equal(text, new CardRenderer().Render(CardRenderer.From(cut)));
    }

    [Theory]
    [InlineData("- a\n\n**Why:** r\n+ wrapped\n", "a|r\n+ wrapped", "1|3,4")]
    [InlineData("- a\r\n\r\n**Why:** r\r\n+ wrapped\r\n", "a|r\n+ wrapped", "1|3,4")]
    [InlineData("- a wrapped sentence about\n  > chat history.\n", "a wrapped sentence about\n> chat history.", "1,2")]
    [InlineData("- a limit of\n  >= 5; more\n", "a limit of\n>= 5; more", "1,2")]
    [InlineData("- a\n  ===\n", "a\n===", "1,2")]
    [InlineData("- a\n> quote\n", "a|> quote", "1|2")]
    public void LinesLandInTheRightFact_AndRoundTrip(string text, string facts, string lines)
    {
        var cut = CutText(text);
        Assert.Equal(facts.Split('|'), cut.Facts.Select(f => f.Text));
        Assert.Equal(lines.Split('|'), cut.Facts.Select(f => string.Join(',', f.SourceLines)));
        Assert.True(cut.Coverage.IsComplete);
        Assert.Equal(text, new CardRenderer().Render(CardRenderer.From(cut)));
    }

    [Theory]
    [InlineData("## Rule\n\n**Why:** r.\n\n**How to apply:**\n- a\n- b\n", "r.|a|b", "5")]
    [InlineData("A.\n**Why:** w.\n**Why:** r.\n**How to apply:**\n- a\n", "A.|r.|a", "4")]
    [InlineData("1. one\n2. two\n\n**How to apply:**\n- a\n", "one|two|a", "4")]
    [InlineData("1. one\r\n\r\n**How to apply:**\r\n- a\r\n", "one|a", "3")]
    [InlineData("## H\n**How to apply:**   \n- a\n", "a", "2")]
    [InlineData("## H\n**Why:**\n\t\n- a\n", "a", "2")]
    [InlineData("A fact.\n\n...\n\n- .\n- b\n", "A fact.|b", "3,5")]
    [InlineData("A fact.\n\n.\n;\n", "A fact.", "3,4")]
    [InlineData("- a\n  - :\n\n    **Why:** r.\n", "a",
        "2")]
    public void EmptyBlock_NoFact_LinesLiteral_AndRoundTrip(string text, string facts, string literals)
    {
        var cut = CutText(text);
        Assert.Equal(facts.Split('|'), cut.Facts.Select(f => f.Text));
        Assert.DoesNotContain(cut.Facts, f => FactNormalizer.Normalize(f.Text).Length == 0);
        Assert.Equal(Enumerable.Range(0, cut.Facts.Count), cut.Facts.Select(f => f.Ordinal));
        foreach (var n in literals.Split(',').Select(int.Parse))
            Assert.Equal(LineUse.Literal, cut.Coverage.Uses[n - 1]);
        Assert.True(cut.Coverage.IsComplete);
        Assert.Equal(text, new CardRenderer().Render(CardRenderer.From(cut)));
    }

    [Fact]
    public void ReasonWithWords_AfterItsLead_StaysAFact()
    {
        Assert.Equal(["r.", "a"], CutText("## H\n**How to apply:** r.\n- a\n").Facts.Select(f => f.Text));
        var wrapped = CutText("## H\n**How to apply:**\nwrapped on the next line.\n").Facts;
        Assert.Equal("\nwrapped on the next line.", Assert.Single(wrapped).Text);
        Assert.Equal("",
            CutText("A.\n**How to apply:**\n- a\n").Facts[0].HowToApply);
        var outer = Assert.Single(CutText("- a\n  - :\n\n    **Why:** r.\n")
            .Facts);
        Assert.Equal(("a", "r."), (outer.Text, outer.Why));
    }

    [Fact]
    public void PlusList_AfterAReasonUnderItsFirstItem_StaysAList()
    {
        var cut = CutText("+ a\n  **Why:** r\n+ b\n+ c\n");
        Assert.Equal(["a", "b", "c"], cut.Facts.Select(f => f.Text));
        Assert.Equal("r", cut.Facts[0].Why);
    }

    [Theory]
    [InlineData("lazy-continuation-lf.md")]
    [InlineData("lazy-continuation-crlf.md")]
    public void LazyContinuation_OneFactPerItem(string name)
    {
        var cut = FixtureFiles.Cut(name);
        Assert.Equal(
            [
                "The first item wraps\nonto a line at column zero.",
                "The second item wraps\nonto a line with one space.",
                "A nested item wraps\nonto a line at its own bullet's column.",
                "An ordered item wraps\nwith two spaces only.",
                "A real new bullet.",
                "A paragraph whose sentence wraps\n+ onto a line that starts with a plus.",
                "Lead-in sentence:",
                "a real bullet after a paragraph"
            ],
            cut.Facts.Select(f => f.Text));
        Assert.Equal(["- ", "- ", "  - ", "1. ", "* "], cut.Facts.Take(5).Select(f => f.Layout.Lead));
        Assert.Equal(["", " ", "  ", "  "], cut.Facts.Take(4).Select(f => f.Layout.Continuation));
    }

    [Fact]
    public void NestedList_EachItemAFact_DepthInLead()
    {
        var cut = FixtureFiles.Cut("nested-lists.md");
        Assert.Equal(["Clothes", "Socks", "Jumper", "Documents", "Passport", "Tickets", "Snacks"],
            cut.Facts.Select(f => f.Text));
        Assert.Equal(["- ", "  - ", "  - ", "- ", "  1. ", "  2. ", "* "], cut.Facts.Select(f => f.Layout.Lead));
    }

    [Fact]
    public void LongFact_FlaggedKeptWhole()
    {
        var cut = FixtureFiles.Cut("long-fact.md");
        Assert.Equal(2, cut.Facts.Count);
        Assert.True(cut.Facts[0].IsLong);
        Assert.Equal(6, cut.Facts[0].Text.Split('\n').Length);
        Assert.True(cut.Facts[1].IsLong);
        Assert.Equal(("- ", "  "), (cut.Facts[1].Layout.Lead, cut.Facts[1].Layout.Continuation));
        Assert.StartsWith("A list item that also runs long,\nover five lines,", cut.Facts[1].Text,
            StringComparison.Ordinal);

        Assert.False(CutText("One.\nTwo.\nThree.\n").Facts[0].IsLong);
        Assert.False(FixtureFiles.Cut("code-with-markers.md").Facts[1].IsLong);
    }

    [Fact]
    public void Continuation_WithoutCommonPrefix_KeptRaw()
    {
        var fact = CutText("    Indented first.\n  less\nnone\n").Facts[0];
        Assert.Equal(("    ", ""), (fact.Layout.Lead, fact.Layout.Continuation));
        Assert.Equal("Indented first.\n  less\nnone", fact.Text);
    }

    [Theory]
    [MemberData(nameof(FixtureFiles.Cards), MemberType = typeof(FixtureFiles))]
    public void Cut_IsDeterministic(string name)
    {
        var doc = FixtureFiles.Parse(name);
        var a = new FactCutter().Cut(doc);
        var b = new FactCutter().Cut(FixtureFiles.Parse(name));
        Assert.Equal(JsonSerializer.Serialize(new { a.Facts, a.Segments }),
            JsonSerializer.Serialize(new { b.Facts, b.Segments }));
    }
}