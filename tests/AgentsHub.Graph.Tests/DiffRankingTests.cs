using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>Ranking a unified diff by the fact's terms, and the cap applied after the ranking (D145).</summary>
public sealed class DiffRankingTests
{
    private const string FileHeader =
        "diff --git a/f.cs b/f.cs\nindex 1111111..2222222 100644\n--- a/f.cs\n+++ b/f.cs\n";

    private static string Hunk(int at, params string[] lines)
    {
        return $"@@ -{at},{lines.Length} +{at},{lines.Length} @@\n" + string.Join('\n', lines) + "\n";
    }

    [Fact]
    public void MatchingHunkFirst_OthersCollapsed()
    {
        var diff = FileHeader + Hunk(1, " a", "-old unrelated", "+new unrelated", " b") +
                   Hunk(10, " c", "-int RescanMinutes = 5;", "+int RescanMinutes = 10;", " d");
        var (hunks, lines, total, cut) = DiffRanking.Rank(diff, ["RescanMinutes"], 300);
        Assert.Equal([1, 0], hunks.Select(h => h.Position));
        Assert.False(hunks[0].Collapsed);
        Assert.Equal(["RescanMinutes"], hunks[0].Matched);
        Assert.True(hunks[1].Collapsed);
        Assert.Empty(hunks[1].Matched);
        Assert.Equal((4, 2, false), (lines, total, cut)); // changed lines: + and -, never context
        Assert.Equal(" c\n-int RescanMinutes = 5;\n+int RescanMinutes = 10;\n d", hunks[0].Text);
        Assert.Equal("@@ -10,4 +10,4 @@", hunks[0].Header);
    }

    [Fact]
    public void IdentifierMatch_NotPlainWords()
    {
        var terms = FactTerms.From("the job runs `MemoryRescanJob` every hour", null, null);
        Assert.Equal(["MemoryRescanJob"], terms);
        var diff = FileHeader + Hunk(1, " // notes", "-the job runs every night", "+the job runs every hour", " // end")
                              + Hunk(20, " namespace X;", "-sealed class MemoryRescanJob",
                                  "+sealed class MemoryRescanTask", " {");
        var (hunks, _, _, _) = DiffRanking.Rank(diff, terms, 300);
        Assert.Equal([1, 0], hunks.Select(h => h.Position));
        Assert.Equal([false, true], hunks.Select(h => h.Collapsed));
    }

    [Fact]
    public void ChangedLinesOutrankContext()
    {
        var diff = FileHeader + Hunk(1, " var x = RescanMinutes;", "-a", "+b", " c") +
                   Hunk(30, " d", "-e", "+var y = RescanMinutes;", " f");
        var (hunks, _, _, _) = DiffRanking.Rank(diff, ["RescanMinutes"], 300);
        Assert.Equal([1, 0], hunks.Select(h => h.Position));
        Assert.All(hunks, h => Assert.False(h.Collapsed)); // a term in context still ranks above nothing
        Assert.All(hunks, h => Assert.Equal(["RescanMinutes"], h.Matched));
    }

    [Fact]
    public void IdentifierCaseMatters_QuotedDoesNot()
    {
        var diff = FileHeader + Hunk(1, " a", "+rescanminutes = 1", " b") + Hunk(30, " c", "+File differs here", " d");
        var (hunks, _, _, _) = DiffRanking.Rank(diff, ["RescanMinutes", "file differs"], 300);
        Assert.Equal([1, 0], hunks.Select(h => h.Position));
        Assert.Equal(["file differs"], hunks[0].Matched);
        Assert.Empty(hunks[1].Matched);
        Assert.True(hunks[1].Collapsed);
    }

    [Fact]
    public void CapAppliedAfterRanking()
    {
        static string Unrelated(int at)
        {
            return Hunk(at, Enumerable.Range(0, 100).Select(i => $"+unrelated {at} {i}").ToArray());
        }

        var matching = Hunk(900,
            Enumerable.Range(0, 9).Select(i => $" context {i}").Append("+int RescanMinutes = 10;").ToArray());
        var diff = FileHeader + Unrelated(1) + Unrelated(200) + Unrelated(400) + Unrelated(600) + matching;
        var (hunks, lines, total, cut) = DiffRanking.Rank(diff, ["RescanMinutes"], 300);
        Assert.Equal(4, hunks[0].Position);
        Assert.Equal(10, hunks[0].Lines); // sent whole and first
        Assert.Contains("+int RescanMinutes = 10;", hunks[0].Text, StringComparison.Ordinal);
        Assert.True(cut);
        Assert.Equal((401, 5), (lines, total)); // 400 unrelated changed lines + its own one
        Assert.Equal(300, hunks.Sum(h => h.Lines));
        Assert.Equal([4, 0, 1, 2], hunks.Select(h => h.Position));
        Assert.Equal(90, hunks[^1].Lines); // the last one cut at the cap
        Assert.Equal(90, hunks[^1].Text.Split('\n').Length);
    }

    [Fact]
    public void NoTerms_GitOrder_NothingCollapsed()
    {
        var diff = FileHeader + Hunk(1, " a", "-b", "+c") + Hunk(10, " d", "-e", "+f") + Hunk(20, " g", "+h");
        var (hunks, lines, total, cut) = DiffRanking.Rank(diff, [], 300);
        Assert.Equal([0, 1, 2], hunks.Select(h => h.Position));
        Assert.All(hunks, h => Assert.False(h.Collapsed));
        Assert.All(hunks, h => Assert.Empty(h.Matched));
        Assert.Equal((5, 3, false), (lines, total, cut));
    }
}