using AgentsHub.Memory.Import;

namespace AgentsHub.Memory.Tests;

public class FactNormalizerTests
{
    [Theory]
    [InlineData("Never amend a pushed commit.", "never  amend a pushed commit")]
    [InlineData("- Keep it short;", "Keep it short")]
    [InlineData("café", "café")]
    [InlineData("Two\nlines", "two lines")]
    public void EqualAfterNormalisation(string a, string b)
    {
        Assert.Equal(FactNormalizer.Normalize(a), FactNormalizer.Normalize(b));
    }

    [Theory]
    [InlineData("Use tabs.", "Use spaces.")]
    [InlineData("Version 1.2", "Version 12")]
    [InlineData("a!", "a")]
    [InlineData("404. Not found", "Not found")]
    public void DifferentStayDifferent(string a, string b)
    {
        Assert.NotEqual(FactNormalizer.Normalize(a), FactNormalizer.Normalize(b));
    }

    [Fact]
    public void Hash_CoversWhyAndHow()
    {
        var plain = FactNormalizer.Hash("Rule.", null, null);
        Assert.Equal(plain, FactNormalizer.Hash("rule", "", null));
        Assert.NotEqual(plain, FactNormalizer.Hash("Rule.", "because", null));
        Assert.NotEqual(FactNormalizer.Hash("Rule.", "x", null), FactNormalizer.Hash("Rule.", null, "x"));
        Assert.Equal(64, plain.Length);
    }

    [Theory]
    [InlineData("Run `git branch -d x` first.",
        "run  `git branch -d x` first")]
    [InlineData("Keep the  Branch list short.", "keep the branch list short")]
    public void ProseAroundCode_EqualAfterNormalisation(string a, string b)
    {
        Assert.Equal(FactNormalizer.Hash(a, null, null), FactNormalizer.Hash(b, null, null));
    }

    [Theory]
    [InlineData("`git branch -d x`", "`git branch -D x`")]
    [InlineData("Run `git branch -d x` first.", "Run `git branch -D x` first.")]
    [InlineData("Use ``a `b` c``.", "Use ``A `b` c``.")]
    [InlineData("```\ngit branch -d x\n```", "```\ngit branch -D x\n```")]
    [InlineData("```yaml\na:\n  b: 1\n```", "```yaml\na:\n    b: 1\n```")]
    public void CodeDifferingInCaseOrSpacing_NeverEqual(string a, string b)
    {
        Assert.NotEqual(FactNormalizer.Hash(a, null, null), FactNormalizer.Hash(b, null, null));
    }

    [Fact]
    public void ExactKind_ComparedAsWritten_LineEndingsApart()
    {
        var table = "| Key | Value |\n|---|---|\n| a | B |";
        Assert.NotEqual(FactNormalizer.Hash(table, null, null, true),
            FactNormalizer.Hash(table.Replace("| B |", "| b |", StringComparison.Ordinal), null, null, true));
        Assert.NotEqual(FactNormalizer.Hash(table, null, null, true),
            FactNormalizer.Hash(table.Replace("| a |", "|  a |", StringComparison.Ordinal), null, null, true));
        Assert.Equal(FactNormalizer.Hash(table, null, null, true),
            FactNormalizer.Hash(table.Replace("\n", "\r\n", StringComparison.Ordinal), null, null, true));
        Assert.NotEqual(FactNormalizer.Hash("plain words", null, null, true),
            FactNormalizer.Hash("plain words", null, null));
    }

    [Fact]
    public void WorkTerms_WholeWord_EarliestThenLongest()
    {
        var m = new WorkTermMatcher(new Dictionary<string, string>
        { ["Acme"] = "Acme", ["Acme Labs"] = "Labs", ["vpn.corp"] = "Acme" });
        Assert.Null(m.MatchedOrg("Acmeville is a town."));
        Assert.Equal("Labs", m.MatchedOrg("At acme labs we test."));
        Assert.Equal("Acme", m.MatchedOrg("Log in to vpn.corp first, then Acme Labs."));
        Assert.Null(WorkTermMatcher.None.MatchedOrg("anything"));
    }

    [Theory]
    [InlineData("AcmeCorpClient")] // a camel-case hump ends the word
    [InlineData("the acme_host entry")] // an underscore is a boundary
    [InlineData("myAcmeToken")]
    [InlineData("ACMEClient")] // an acronym before a word
    [InlineData("acme2 and 7acme")] // a digit is a boundary
    [InlineData("Acmeville, then acme-host")] // a later match after one that is no word
    public void WorkTerms_MatchAtHumpsUnderscoresAndDigits(string text)
    {
        Assert.Equal("Acme",
            new WorkTermMatcher(new Dictionary<string, string> { ["acme"] = "Acme" }).MatchedOrg(text));
    }

    [Theory]
    [InlineData("Acmeville is a town.")]
    [InlineData("the pacmen")]
    [InlineData("ACMEX")]
    public void WorkTerms_NeverInsideAWord(string text)
    {
        Assert.Null(new WorkTermMatcher(new Dictionary<string, string> { ["acme"] = "Acme" }).MatchedOrg(text));
    }

    [Fact]
    public void WorkTerms_SearchOutOfTime_CountsAsWork()
    {
        // no time at all: every search gives up, and giving up is never "personal"
        var m = new WorkTermMatcher(new Dictionary<string, string> { ["acme"] = "Acme" }, TimeSpan.FromTicks(1));
        var text = string.Concat(Enumerable.Repeat("acmeville pacmen ", 20_000));
        Assert.Equal(new WorkTermHit("Acme", true), m.Match(text));
        Assert.Equal("Acme", m.MatchedOrg(text));
        Assert.Equal(new WorkTermHit("Acme", false),
            new WorkTermMatcher(new Dictionary<string, string> { ["acme"] = "Acme" }).Match("at acme"));
    }
}