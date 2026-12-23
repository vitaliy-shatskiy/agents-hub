using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>The terms of a fact that rank a diff, one rule per test.</summary>
public sealed class FactTermsTests
{
    [Fact]
    public void Identifiers_Paths_Quoted_AreTerms()
    {
        Assert.Equal(["deploy/install-service.ps1", "install-service.ps1", "RescanMinutes", "run-checks"],
            FactTerms.From("The `run-checks` job reads Memory:RescanMinutes from deploy/install-service.ps1 every hour",
                null, null));
    }

    [Fact]
    public void PlainWords_NeverTerms()
    {
        Assert.Empty(FactTerms.From("the hub runs every night at 300", null, null));
    }

    [Fact]
    public void DigitsAndSeparators_NeverTerms()
    {
        Assert.Empty(FactTerms.From("verified 2026-10-09, again on 09.10, version 1.5", null, null));
        // control: a . or - between letters is a name
        Assert.Equal(["v1.5-beta"], FactTerms.From("version v1.5-beta", null, null));
    }

    [Fact]
    public void TwoCharacterTokens_Dropped()
    {
        Assert.Empty(FactTerms.From("D9 and x1 changed", null, null));
        Assert.Equal(["D95"],
            FactTerms.From("D95 changed", null, null)); // control: the same rule at 3 characters keeps it
    }

    [Fact]
    public void QuotedPhrase_IsOneTerm()
    {
        Assert.Equal(["file differs"], FactTerms.From("he said \"file differs\"", null, null));
        Assert.Empty(FactTerms.From("he said \"one two three four five six\"", null, null)); // over five words: no term
    }

    [Fact]
    public void WhyAndHow_Included_Distinct_Capped()
    {
        // 40 identifiers of distinct lengths (i + 4), spread over text, why and how, some repeated
        static string Id(int i)
        {
            return "Ab" + new string('c', i) + "D";
        }

        var text = string.Join(' ', Enumerable.Range(0, 40).Where(i => i % 2 == 0).Select(Id)) + " " + Id(38) + " " +
                   Id(10);
        var why = string.Join(' ', Enumerable.Range(0, 40).Where(i => i % 2 == 1 && i % 3 == 1).Select(Id)) + " " +
                  Id(38);
        var how = string.Join(' ', Enumerable.Range(0, 40).Where(i => i % 2 == 1 && i % 3 != 1).Select(Id));
        var terms = FactTerms.From(text, why, how);
        Assert.Equal(SourceHistoryLimits.MaxTerms, terms.Count);
        Assert.Equal(Enumerable.Range(10, 30).Reverse().Select(Id), terms); // longest first, no duplicate
        Assert.Contains(Id(37), terms); // from why only
        Assert.Contains(Id(39), terms); // from how only
    }
}
