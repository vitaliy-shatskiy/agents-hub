using System.Text.RegularExpressions;

namespace AgentsHub.Architecture.Tests;

/// <summary>A text the product shows never names a decision by its number: only the design notes know what it stands for. Comments may.</summary>
[Trait("Category", "Integration")]
public sealed partial class DecisionNumberTests
{
    [Fact]
    public void ProductSources_StringLiterals_NameNoDecision()
    {
        var src = Path.Combine(RepoRoot.Find(), "src");
        var files = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(src, f))
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(d => d is "bin" or "obj"))
            .ToList();

        var findings = files.SelectMany(f => File.ReadLines(Path.Combine(src, f))
            .Select((line, i) => (Text: line, Number: i + 1))
            .Where(l => NamesADecision(l.Text))
            .Select(l => $"{f}:{l.Number}: {l.Text.Trim()}")).ToList();

        Assert.NotEmpty(files);
        Assert.True(findings.Count == 0,
            "a text names a decision by its number (say it in words, or move the number to a comment):\n" + string.Join('\n', findings));
    }

    [Theory]
    [InlineData("throw new RefusedException(\"no roots (D55)\");", true)]
    [InlineData("\"merges facts (D96, D97)\",", true)]
    [InlineData("var a = \"text\"; // the rule of D92", false)]
    [InlineData("/// <summary>The \"switch\" (D92).</summary>", false)]
    [InlineData("var id = \"ID12 and D1\";", false)]
    public void NamesADecision_LiteralOrComment(string line, bool expected)
    {
        Assert.Equal(expected, NamesADecision(line));
    }

    private static bool NamesADecision(string line)
    {
        return InLiteral().IsMatch(Comment().Replace(line, "", 1));
    }

    [GeneratedRegex(@"""[^""]*\bD\d{2,3}\b", RegexOptions.NonBacktracking)]
    private static partial Regex InLiteral();

    [GeneratedRegex(@"(?:^|\s)//.*", RegexOptions.NonBacktracking)]
    private static partial Regex Comment();
}
