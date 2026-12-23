using System.Text;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Tests.Fixtures;

namespace AgentsHub.Memory.Tests;

public class CardParserTests
{
    private static CardDocument ParseText(string text)
    {
        return new CardParser().Parse(new CardSource("inline.md", text, false));
    }

    [Fact]
    public void Frontmatter_KnownAndUnknownKeys()
    {
        var fm = FixtureFiles.Parse("unknown-metadata.md").Frontmatter!;
        Assert.Equal("garden-watering", fm.Name);
        Assert.Equal("Watering plan: tomatoes, basil", fm.Description);
        Assert.Equal("user", fm.Type);
        Assert.Equal(["metadata.origin", "metadata.tags", "metadata.reviewed", "colour"], fm.OtherKeys);
        Assert.Equal((1, 12), (fm.FirstLine, fm.LastLine));
        Assert.StartsWith("---\nname: garden-watering\n", fm.Raw, StringComparison.Ordinal);
        Assert.EndsWith("colour: green\n---", fm.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Frontmatter_BlockScalarLines_AreTheValueNotKeys()
    {
        var doc = ParseText(
            "---\nname: x\ndescription: >\n  Note: folded\n  over two lines\nmetadata:\n  type: user\n---\nBody.\n");
        Assert.Equal("Note: folded over two lines", doc.Frontmatter!.Description);
        Assert.Equal("user", doc.Frontmatter.Type);
        Assert.Empty(doc.Frontmatter.OtherKeys);
    }

    [Fact]
    public void NoFrontmatter_AllBody()
    {
        var doc = FixtureFiles.Parse("no-frontmatter.md");
        Assert.Null(doc.Frontmatter);
        Assert.Equal(1, doc.Blocks[0].FirstLine);
        Assert.Equal([BlockKind.Paragraph, BlockKind.Blank, BlockKind.ListItem, BlockKind.ListItem],
            doc.Blocks.Select(b => b.Kind));
    }

    [Fact]
    public void UnclosedFrontmatter_IsBody()
    {
        var doc = FixtureFiles.Parse("unclosed-frontmatter.md");
        Assert.Null(doc.Frontmatter);
        Assert.Equal(BlockKind.Rule, doc.Blocks[0].Kind);
        Assert.Equal("---", doc.Blocks[0].Text);
        Assert.Equal("So everything here is body text.", doc.Blocks[^1].Text);
    }

    [Theory]
    [InlineData("plain-lf.md", LineEnding.Lf)]
    [InlineData("plain-crlf.md", LineEnding.CrLf)]
    [InlineData("mixed-endings.md", LineEnding.Mixed)]
    public void CrLf_LfMixed_Detected(string name, LineEnding expected)
    {
        var doc = FixtureFiles.Parse(name);
        Assert.Equal(expected, doc.LineEnding);
        Assert.True(doc.EndsWithNewline);
        Assert.DoesNotContain(doc.Lines, l => l.EndsWith('\r'));
    }

    [Fact]
    public void NoFinalNewline_Detected()
    {
        var doc = FixtureFiles.Parse("no-final-newline.md");
        Assert.False(doc.EndsWithNewline);
        Assert.Equal("The last line has no line ending.", doc.Lines[^1]);
    }

    [Fact]
    public void Bom_FlaggedNotInLines()
    {
        Assert.Equal([0xEF, 0xBB, 0xBF], FixtureFiles.Bytes("bom.md")[..3]);
        var doc = FixtureFiles.Parse("bom.md");
        Assert.True(doc.HasBom);
        Assert.Equal("---", doc.Lines[0]);
        Assert.Equal("with-bom", doc.Frontmatter!.Name);
    }

    [Fact]
    public void InvalidUtf8_NotDecoded()
    {
        Assert.False(CardParser.TryDecode("bad.md", [(byte)'a', 0xC3, 0x28, (byte)'\n'], out var source));
        Assert.Null(source);
    }

    [Fact]
    public void Cyrillic_DecodedAsUtf8()
    {
        var doc = FixtureFiles.Parse("cyrillic.md");
        Assert.Equal("Нотатки українською мовою", doc.Frontmatter!.Description);
        Assert.Equal(Encoding.UTF8.GetString(FixtureFiles.Bytes("cyrillic.md")), string.Join('\n', doc.Lines) + "\n");
    }

    [Fact]
    public void Code_ContentNeverParsed()
    {
        var doc = FixtureFiles.Parse("code-with-markers.md");
        var code = doc.Blocks.Where(b => b.Kind == BlockKind.Code).ToList();
        Assert.Equal(2, code.Count);
        Assert.Equal((10, 17), (code[0].FirstLine, code[0].LastLine));
        Assert.Contains(
            "# not a heading\n---\n**Why:** inside code, not a field\n[[not-a-link-in-code]]\n~~~\nstill code",
            code[0].Text,
            StringComparison.Ordinal);
        Assert.Equal((19, 21), (code[1].FirstLine, code[1].LastLine));
        Assert.DoesNotContain(doc.Blocks,
            b => b.Kind is BlockKind.Heading or BlockKind.Rule or BlockKind.Why or BlockKind.ListItem);
    }

    [Fact]
    public void Code_UnclosedFence_RunsToTheEnd()
    {
        var doc = ParseText("Text.\n```\n# inside\n- inside\n");
        Assert.Equal([BlockKind.Paragraph, BlockKind.Code], doc.Blocks.Select(b => b.Kind));
        Assert.Equal(4, doc.Blocks[1].LastLine);
    }

    [Fact]
    public void Table_WithPipesAndBrackets()
    {
        var doc = FixtureFiles.Parse("table-with-brackets.md");
        var table = Assert.Single(doc.Blocks, b => b.Kind == BlockKind.Table);
        Assert.Equal((8, 12), (table.FirstLine, table.LastLine));
        Assert.Contains("| B | --- | empty for now |", table.Text, StringComparison.Ordinal);
        Assert.Contains("[[not-a-link]]", table.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(doc.Blocks, b => b.Kind == BlockKind.Rule);
    }

    [Theory]
    [InlineData("- item\n  continued\nat column zero\n", 3)] // CommonMark lazy continuation: any indent
    [InlineData("- item\n one space\n", 2)]
    [InlineData("  - item\n  at the bullet's own column\n", 2)]
    [InlineData("1. item\n  two spaces under a three-wide marker\n", 2)]
    [InlineData("- item\r\nat column zero, CRLF\r\n", 2)]
    public void ListItem_LazyContinuation_StaysInTheItem(string text, int lines)
    {
        var block = Assert.Single(ParseText(text).Blocks);
        Assert.Equal((BlockKind.ListItem, 1, lines), (block.Kind, block.FirstLine, block.LastLine));
    }

    [Theory]
    [InlineData("A sentence that wraps\n+ onto a plus line.\n")]
    [InlineData("A sentence that wraps\r\n  + onto an indented plus line.\r\n")]
    [InlineData("**Why:** a reason that wraps\n+ onto a plus line.\n")]
    public void Paragraph_WrappedPlusLine_StaysInTheParagraph(string text)
    {
        Assert.Equal(2, Assert.Single(ParseText(text).Blocks).LastLine);
    }

    [Theory]
    [InlineData("- one\n- two\n* three\n1. four\n2) five\n+ six\n", 6)]
    [InlineData("- one\n  - nested\n lazy line of the nested item\n- two\n", 3)]
    [InlineData("Lead-in:\n- a bullet\n* another\n1. ordered\n", 3)]
    public void NewBullet_StillStartsANewItem(string text, int items)
    {
        Assert.Equal(items, ParseText(text).Blocks.Count(b => b.Kind == BlockKind.ListItem));
    }

    [Theory]
    [InlineData("- a\n> quote\n")]
    [InlineData("- a\n<!-- note -->\n")]
    [InlineData("- a\n<details>\n")]
    [InlineData("- a\n</div>\n")]
    [InlineData("- a\n # head\n")]
    [InlineData("- a\n===\n")]
    [InlineData("- a\n -\n")]
    [InlineData("- a\r\n> quote\r\n")]
    public void ListItem_LazyLineThatInterruptsAParagraph_StartsItsOwnBlock(string text)
    {
        var doc = ParseText(text);
        Assert.Equal(2, doc.Blocks.Count);
        Assert.Equal((BlockKind.ListItem, 1), (doc.Blocks[0].Kind, doc.Blocks[0].LastLine));
        Assert.Equal(2, doc.Blocks[1].FirstLine);
    }

    [Theory]
    [InlineData("- a\n  indented text\n")]
    [InlineData("- a\nplain lazy <b>text</b> > more\n")]
    [InlineData("- a\n  #hashtag, not a heading\n")]
    // at or right of the item's text column, a line that would interrupt a paragraph is wrapped prose of the item
    [InlineData("- a wrapped sentence about\n  > chat history.\n")]
    [InlineData("- a limit of\n  >= 5; more\n")]
    [InlineData("- a\n  <details>\n")]
    [InlineData("- a\n  ===\n")]
    [InlineData("- a\n  --\n")]
    [InlineData("- a\n   ### heading-like line at the text column\n")]
    [InlineData("1. a\n   > quote at the text column\n")]
    [InlineData("- a\r\n  > CRLF\r\n")]
    public void ListItem_PlainLine_StillContinues(string text)
    {
        Assert.Equal(2, Assert.Single(ParseText(text).Blocks).LastLine);
    }

    [Fact]
    public void PlusItems_AfterAReasonUnderAnItem_AreItems()
    {
        var doc = ParseText("+ a\n  **Why:** r\n+ b\n+ c\n");
        Assert.Equal([BlockKind.ListItem, BlockKind.Why, BlockKind.ListItem, BlockKind.ListItem],
            doc.Blocks.Select(b => b.Kind));
        Assert.Equal(2,
            ParseText("**Why:** outside a list\n+ wraps.\n").Blocks[0]
                .LastLine);
    }

    [Theory]
    [InlineData("- a\n\n**Why:** r\n+ wrapped\n", 4)] // the reason left the list: "+ " wraps it
    [InlineData("1. a\n\n  **Why:** r\n+ wrapped\n",
        4)] // two spaces, left of the three-wide marker's text: left the list
    [InlineData("- a\n\n  **Why:** r\n+ b\n", 3)] // under the item's text: still in the list, "+ " is the next item
    [InlineData("- a\n  - b\n\n  **Why:** r\n+ c\n", 4)] // under the parent item's text
    public void PlusLine_AfterAReason_WrapsItOnlyWhenTheReasonLeftTheList(string text, int reasonEnds)
    {
        var reason = Assert.Single(ParseText(text).Blocks, b => b.Kind == BlockKind.Why);
        Assert.Equal(reasonEnds, reason.LastLine);
    }

    [Theory]
    [InlineData(
        "---\nmetadata:\n  type:\ntype: project\n---\nBody.\n")] // an empty metadata.type: untyped, never the top-level value
    [InlineData("---\ntype: project\nmetadata:\n  type: ''\n---\nBody.\n")]
    public void Frontmatter_EmptyMetadataType_StaysUntyped(string text)
    {
        Assert.Null(ParseText(text).Frontmatter!.Type);
    }

    [Fact]
    public void Frontmatter_TypeAsAListEntry_IsNotTheType()
    {
        var fm = ParseText("---\n- type: user\n---\nBody.\n").Frontmatter!;
        Assert.Null(fm.Type);
        Assert.Contains("type", fm.OtherKeys);
    }

    [Fact]
    public void ListItem_EndsAtABlockStart()
    {
        var doc = ParseText(
            "- item\n# Heading\n- item\n```\ncode\n```\n- item\n**Why:** reason\n- item\n| a |\n|---|\n- item\n\nafter a blank\n");
        Assert.Equal([
            BlockKind.ListItem, BlockKind.Heading, BlockKind.ListItem, BlockKind.Code, BlockKind.ListItem,
            BlockKind.Why,
            BlockKind.ListItem, BlockKind.Table, BlockKind.ListItem, BlockKind.Blank, BlockKind.Paragraph
        ], doc.Blocks.Select(b => b.Kind));
    }

    [Theory]
    [InlineData("---\nname: x\ntype: feedback\n---\nBody.\n", "feedback")]
    [InlineData("---\ntype: project\nmetadata:\n  type: user\n---\nBody.\n", "user")]
    [InlineData("---\nmetadata:\n  type: user\ntype: project\n---\nBody.\n", "user")]
    [InlineData("---\nmetadata:\n  origin: x\ntype: project\n---\nBody.\n", "project")]
    [InlineData("---\ntype: banana\n---\nBody.\n",
        "banana")] // read as written; the import lists an unknown value as untyped
    [InlineData("---\nname: x\n---\nBody.\n", null)]
    public void Frontmatter_TopLevelType_WhenMetadataTypeAbsent(string text, string? type)
    {
        var fm = ParseText(text).Frontmatter!;
        Assert.Equal(type, fm.Type);
        Assert.DoesNotContain("type", fm.OtherKeys);
    }

    [Fact]
    public void Frontmatter_TopLevelType_Fixture()
    {
        var fm = FixtureFiles.Parse("top-level-type.md").Frontmatter!;
        Assert.Equal(("old-shape", "project"), (fm.Name, fm.Type));
        Assert.Empty(fm.OtherKeys);
    }

    [Fact]
    public void NestedList_DepthFromIndentation()
    {
        var doc = FixtureFiles.Parse("nested-lists.md");
        Assert.Equal([0, 1, 1, 0, 1, 1, 0], doc.Blocks.Where(b => b.Kind == BlockKind.ListItem).Select(b => b.Depth));
    }

    [Theory]
    [MemberData(nameof(FixtureFiles.Cards), MemberType = typeof(FixtureFiles))]
    public void Blocks_CarryExactSourceLines(string name)
    {
        var doc = FixtureFiles.Parse(name);
        var next = doc.Frontmatter is { } fm ? fm.LastLine + 1 : 1;
        foreach (var b in doc.Blocks)
        {
            Assert.Equal(next, b.FirstLine);
            Assert.True(b.LastLine >= b.FirstLine);
            Assert.Equal(string.Join('\n', doc.Lines.Skip(b.FirstLine - 1).Take(b.LastLine - b.FirstLine + 1)), b.Text);
            next = b.LastLine + 1;
        }

        Assert.Equal(doc.Lines.Count + 1, next);
    }

    [Fact]
    public void EmptyFile_OneBlankLine()
    {
        var doc = ParseText("");
        Assert.Equal([""], doc.Lines);
        Assert.False(doc.EndsWithNewline);
        Assert.Equal(BlockKind.Blank, Assert.Single(doc.Blocks).Kind);
    }
}