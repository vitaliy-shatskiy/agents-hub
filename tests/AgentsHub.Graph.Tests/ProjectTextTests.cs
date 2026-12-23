using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Graph.Tests;

/// <summary>The C# blanker: offsets and lines kept, strings read by their own kind.</summary>
public sealed class ProjectTextTests
{
    /// <summary>A verbatim string holding one quote (<c>@""""</c>) is a verbatim string, not the opening of a raw one.</summary>
    [Theory]
    [InlineData("var q = @\"\"\"\"; var x = Code();")]
    [InlineData("var q = $@\"\"\"\"; var x = Code();")]
    [InlineData("var q = @$\"\"\"\"; var x = Code();")]
    public void Blank_VerbatimStringHoldingOneQuote_CodeAfterItKept(string src)
    {
        var b = ProjectText.Blank(src);

        Assert.Equal(src.Length, b.Length);
        Assert.EndsWith("var x = Code();", b, StringComparison.Ordinal);
    }

    /// <summary>A raw string is still read as one: its quotes and brackets are blanked.</summary>
    [Fact]
    public void Blank_RawString_ContentBlanked()
    {
        const string src = "var q = \"\"\"\n{ \"a\" }\n\"\"\"; var x = Code();";

        var b = ProjectText.Blank(src);

        Assert.Equal(src.Length, b.Length);
        Assert.DoesNotContain("{", b, StringComparison.Ordinal);
        Assert.EndsWith("var x = Code();", b, StringComparison.Ordinal);
    }

    /// <summary>A string the line ends before it is closed keeps that newline: the text keeps its length and its line numbers.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Blank_StringOpenAtTheLineEnd_NewlineKept(bool strings)
    {
        const string src = "var s = \"abc\nvar y = 1;\n";

        var b = strings ? ProjectText.Blank(src) : ProjectText.BlankComments(src);

        Assert.Equal(src.Length, b.Length);
        Assert.Equal(src.Count(c => c == '\n'), b.Count(c => c == '\n'));
        Assert.EndsWith("\nvar y = 1;\n", b, StringComparison.Ordinal);
    }
}