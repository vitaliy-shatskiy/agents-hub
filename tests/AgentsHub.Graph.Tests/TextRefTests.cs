using System.Reflection;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

public class TextRefTests
{
    private static readonly HashSet<string> Keys = ["DEMO", "APP"];

    private static ParseInput In(string text, string? repo = null, NodeRef? source = null)
    {
        return new ParseInput("/mem/card.md", text, 1, Keys, repo, source);
    }

    private static IReadOnlyList<string> Targets(IGraphParser p, ParseInput input)
    {
        return [.. p.Parse(input).Edges.Select(e => e.To.Key)];
    }

    [Theory]
    [InlineData("See [[coffee-machine]].", "coffee-machine")]
    [InlineData("See [[coffee-machine|the machine]] and [[kettle]].", "coffee-machine,kettle")]
    [InlineData("[[a]] [[a]] once", "a")]
    [InlineData("[[Not Kebab]] [[UPPER]] [[trailing-]] [[]]", "")]
    [InlineData("inline `[[in-code]]` is code, [[out]] is not", "out")]
    [InlineData("``a `[[x]]` b`` then [[y]]", "y")]
    [InlineData("a `code\n[[x]] code` b [[y]]", "y")] // an inline code span may run over lines
    [InlineData("\\[[escaped]] and [[real]]", "real")]
    [InlineData("```x``` is inline code, [[a]]\n[[b]]", "a,b")] // a backtick fence's info string holds no backtick
    [InlineData("| no separator row, no table [[a]]\nnext", "a")]
    [InlineData("| h | [[x]] |\n---|---\n| [[y]] |\n[[z]]", "z")] // the cutter's table: header, separator, `|` rows
    public void CardLinks(string text, string expected)
    {
        Assert.Equal(expected.Length == 0 ? [] : expected.Split(','), Targets(new CardLinkParser(), In(text)));
    }

    [Fact]
    public void CodeFence_HidesCardLinksOnly()
    {
        const string text =
            "```\n[[in-fence]] DEMO-4 src/a/b.cs\n```\n~~~\n[[also]]\n~~~\n| [[in-table]] | DEMO-5 |\n|---|---|\n[[after]]\n";
        Assert.Equal(["after"], Targets(new CardLinkParser(), In(text)));
        Assert.Equal(["DEMO-4", "DEMO-5"], Targets(new TaskIdParser(), In(text))); // a task id in code is a real reference
        Assert.Equal(["/repo/src/a/b.cs"], Targets(new PathParser(), In(text, "/repo")));
    }

    [Fact]
    public void CardLink_IsAnUnresolvedCardRef_WithItsLineAndLabel()
    {
        var r = new CardLinkParser().Parse(In("one\n\nsee [[kettle|Kettle notes]]"));
        var edge = Assert.Single(r.Edges);
        Assert.Equal((EdgeKinds.LinksTo, NodeKinds.CardRef, 3), (edge.Kind, edge.To.Kind, edge.Line));
        Assert.Equal(new NodeRef(NodeKinds.File, "/mem/card.md"), edge.From);
        var node = Assert.Single(r.Nodes);
        Assert.Equal(("kettle", (bool?)true),
            (node.Label, node.IsUnresolved)); // the slug: a card's own |label is no opinion on the node
    }

    [Fact]
    public void CardLink_FromAFact_Cites()
    {
        var fact = new NodeRef(NodeKinds.Fact, "F-7");
        Assert.Equal(EdgeKinds.Cites,
            Assert.Single(new CardLinkParser().Parse(In("see [[kettle]]", source: fact)).Edges).Kind);
        var card = new NodeRef(NodeKinds.Card, "kettle-notes");
        Assert.Equal(EdgeKinds.LinksTo,
            Assert.Single(new CardLinkParser().Parse(In("see [[kettle]]", source: card)).Edges).Kind);
    }

    [Theory]
    [InlineData("code-with-markers.md", "real-link")]
    [InlineData("table-with-brackets.md", "")]
    public void MemoryFixtures_CardLinksAsTheCutterSeesThem(string fixture, string expected)
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot.Find(), "tests", "AgentsHub.Memory.Tests", "Fixtures",
            fixture));
        var input = new ParseInput("/mem/" + fixture, text, 1, Keys, "/repo");
        Assert.Equal(expected.Length == 0 ? [] : expected.Split(','), Targets(new CardLinkParser(), input));
        IGraphParser[] others = [new TaskIdParser(), new PathParser(), new CommitParser()];
        Assert.All(others, p => Assert.Empty(p.Parse(input).Edges));
    }

    [Theory]
    [InlineData("Closed DEMO-12 and APP-3.", "DEMO-12,APP-3")]
    [InlineData("demo-12 is lower case", "")]
    [InlineData("DEMO-012 has a leading zero", "DEMO-12")]
    [InlineData("DEMO-0 is no task", "")]
    [InlineData("XDEMO-12 and DEMO-12x are no ids", "")]
    [InlineData("F-311 is a fact id, UTF-8 is an encoding", "")]
    [InlineData("DEMO-\u0661\u0662 has Arabic-Indic digits", "")]
    public void TaskIds(string text, string expected)
    {
        Assert.Equal(expected.Length == 0 ? [] : expected.Split(','), Targets(new TaskIdParser(), In(text)));
    }

    [Fact]
    public void UnknownProjectKey_Ignored()
    {
        Assert.Empty(Targets(new TaskIdParser(), In("ZZ-9 and QQ-1")));
        Assert.Empty(new TaskIdParser().Parse(new ParseInput("/x.md", "DEMO-1", 1))
            .Edges); // no keys: nothing is a task id
    }

    [Theory]
    [InlineData(@"Edit C:\work\hub\src\a.cs now.", null, "C:/work/hub/src/a.cs")]
    [InlineData("Edit c:/work/hub/ now.", null, "C:/work/hub")]
    [InlineData("Logs in /var/log/hub.log, and /etc/hub/.", null, "/var/log/hub.log,/etc/hub")]
    [InlineData("See src/Modules/Memory/MemoryService.cs.", "/repo", "/repo/src/Modules/Memory/MemoryService.cs")]
    [InlineData(@"See src\a\b.cs, docs/spec.md;", "C:\\work\\hub", "C:/work/hub/src/a/b.cs,C:/work/hub/docs/spec.md")]
    [InlineData("See ./docs//spec.md", "/repo", "/repo/docs/spec.md")]
    [InlineData("See ./docs//spec.md, C:/a/b.cs", null, "C:/a/b.cs")] // no repository: a relative path names no file
    [InlineData("~/.claude/settings.json, %ProgramData%/hub/x.json, $HOME/.config/x, ${HOME}/a/b.md", "/repo", "")]
    [InlineData("See tests/AgentsHub.Memory.Tests/Fixtures/x.md", "/repo",
        "/repo/tests/AgentsHub.Memory.Tests/Fixtures/x.md")]
    [InlineData("the directory tests/AgentsHub.Memory.Tests/ holds them", "/repo", "")]
    [InlineData("HTTP/1.1, 1.5/2.5, v1.2/v1.3, e.g./i.e. and 07.10.2026/08.10.2026", "/repo", "")]
    [InlineData("github.com/o/r/blob/main/a.cs and www.example.org/x/y.md", "/repo", "")]
    [InlineData("src/.gitignore and docs/.config/x.json", "/repo", "/repo/src/.gitignore,/repo/docs/.config/x.json")]
    [InlineData("https://example.org/docs/spec.md is a URL, /api is one segment", null, "")]
    [InlineData("e.g. v1.2 and node.js are no paths", null, "")]
    public void Paths(string text, string? repo, string expected)
    {
        Assert.Equal(expected.Length == 0 ? [] : expected.Split(','), Targets(new PathParser(), In(text, repo)));
    }

    [Theory]
    [InlineData("fixed in commit 6954082", "/repo@6954082")]
    [InlineData("Commits a5d9511 and more", "/repo@a5d9511")]
    [InlineData("pushed repo@C21A5A4 today", "/repo@c21a5a4")]
    [InlineData("on repo 9fd1b9e the build broke", "/repo@9fd1b9e")]
    [InlineData("deadbeef and #c0ffee1 are colours", "")]
    [InlineData("commit 12345 is too short", "")]
    [InlineData("reverted commit `90a9fdb`", "/repo@90a9fdb")]
    [InlineData("commits 6954082, a5d9511 and c21a5a4", "/repo@6954082,/repo@a5d9511,/repo@c21a5a4")]
    [InlineData("commit: 6954082", "/repo@6954082")]
    [InlineData("https://github.com/o/repo/commit/6954082abc", "/repo@6954082abc")]
    [InlineData("mail dev@abc1234.com or ping @1234567", "")]
    [InlineData("commits 1000000 rows", "")] // all digits: a number, unless the context leaves no doubt
    [InlineData("repo 1234567 rows, commits `7654321`", "/repo@7654321")]
    [InlineData("commits 1234567 and abc1234", "/repo@1234567,/repo@abc1234")]
    [InlineData("repo@abc1234.com is a host", "")]
    public void Commits(string text, string expected)
    {
        Assert.Equal(expected.Length == 0 ? [] : expected.Split(','), Targets(new CommitParser(), In(text, "/repo")));
    }

    [Fact]
    public void HexWord_NotACommitWithoutContext()
    {
        Assert.Empty(Targets(new CommitParser(), In("the hash 6954082abc is here", "/repo")));
        Assert.Empty(Targets(new CommitParser(), In("commit 6954082"))); // no repository: a hash means nothing
    }

    [Fact]
    public void Commits_UnderTheRepositorysNameOrPath()
    {
        var input = In("C:/work/hub@69540ab, hub 1234abc, other/hub@a5d9511, xhub@c21a5a4", @"C:\work\hub");
        Assert.Equal(["C:/work/hub@69540ab", "C:/work/hub@1234abc"], Targets(new CommitParser(), input));
    }

    [Theory]
    [InlineData("commit abcdef1 ", 20_000, "/repo@abcdef1")] // 300 KB, 20k hits
    [InlineData("x.", 150_000, "")] // one 300 KB token: no regex may rescan it from every position
    [InlineData("a.com.", 50_000, "")]
    [InlineData("a/", 150_000, "")]
    [InlineData("` x ``", 50_000, "")]
    [InlineData("| a |\n", 50_000, "")]
    public void LongText_ParsesWithinTheMatchTimeout(string token, int count, string expected)
    {
        // a pattern that rescans the token from every position runs past ParseLimits.MatchTimeout and throws here
        AssertParses(string.Concat(Enumerable.Repeat(token, count)), expected);
    }

    /// <summary>Unclosed backtick runs of every length: a scan to the end from every opener is quadratic.</summary>
    [Fact]
    public void LongText_UnclosedBacktickRunsOfEveryLength_ParsesWithinTheMatchTimeout()
    {
        AssertParses(string.Concat(Enumerable.Range(2, 1099).Select(n => new string('`', n) + "a")), "");
    }

    private static void AssertParses(string text, string expected)
    {
        IGraphParser[] parsers = [new CardLinkParser(), new TaskIdParser(), new PathParser(), new CommitParser()];
        var edges = parsers.SelectMany(p => p.Parse(In(text, "/repo")).Edges).ToList();
        Assert.Equal(expected.Length == 0 ? [] : expected.Split(','), edges.Select(e => e.To.Key));
    }

    /// <summary>
    ///     Every parser regex carries <see cref="ParseLimits.MatchTimeout" />, so runaway backtracking throws instead of
    ///     hanging.
    /// </summary>
    [Fact]
    public void ParserRegexes_AllCarryTheMatchTimeout()
    {
        Type[] types =
        [
            .. typeof(TextRefScan).Assembly.GetTypes().Where(t => t.Namespace == typeof(TextRefScan).Namespace),
            typeof(HarnessText), typeof(HookCalleesParser)
        ];
        var regexes = (
            from t in types
            from m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.DeclaredOnly)
            where m.ReturnType == typeof(Regex) && m.GetParameters().All(p => p.ParameterType == typeof(string))
            // a per-repository or per-name regex is built from a literal: "/repo" stands for it
            select (Name: $"{t.Name}.{m.Name}",
                Regex: (Regex)m.Invoke(null, [.. m.GetParameters().Select(_ => (object)"/repo")])!)).ToList();
        // the inline code span is a linear scanner, not a regex (TextRefScan.BlankCodeSpans)
        Assert.True(regexes.Count >= 25, $"found {regexes.Count} regexes");
        Assert.All(regexes, r => Assert.True(r.Regex.MatchTimeout == ParseLimits.MatchTimeout, r.Name));
    }

    [Fact]
    public void FactText_ParsedLikeAFile_FromTheFactNode()
    {
        var fact = new NodeRef(NodeKinds.Fact, "F-7");
        var input = In("Pinned in DEMO-3, see src/a.cs and [[kettle]], commit 6954082.", "/repo", fact);
        IGraphParser[] parsers = [new CardLinkParser(), new TaskIdParser(), new PathParser(), new CommitParser()];
        var edges = parsers.SelectMany(p => p.Parse(input).Edges).ToList();
        Assert.Equal(4, edges.Count);
        Assert.All(edges, e => Assert.Equal((fact, 1), (e.From, e.Line ?? 0)));
        Assert.Equal(["card-links", "task-ids", "paths", "commits"], parsers.Select(p => p.Name));
    }

    [Fact]
    public void EveryEdge_HasItsLine_CrLfToo()
    {
        var edges = new TaskIdParser().Parse(In("a\r\nb DEMO-1\r\nc\r\nDEMO-2")).Edges;
        Assert.Equal([2, 4], edges.Select(e => e.Line ?? 0));
    }

    [Theory]
    [InlineData(@"C:\a\b\", "C:/a/b")]
    [InlineData("c:/a", "C:/a")]
    [InlineData("./x//y/", "x/y")]
    [InlineData("/", null)]
    [InlineData("  ", null)]
    public void NormalizePath(string raw, string? expected)
    {
        Assert.Equal(expected, TextRefScan.NormalizePath(raw));
    }

    [Fact]
    public void Accepts_TextFiles()
    {
        Assert.True(new PathParser().Accepts("/a/b.MD"));
        Assert.False(new PathParser().Accepts("/a/b.cs"));
    }
}
