using System.Text;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

public sealed partial class HarnessParserTests
{
    [Theory]
    [InlineData("run `node brew.js` now", "brew.js")] // backticks
    [InlineData("node brew.js", "brew.js")] // a command in front
    [InlineData("see [the tool](brew.js)", "brew.js")] // a markdown link
    [InlineData("brew.js is fine", "")] // a bare name in prose
    [InlineData("https://example.com/brew.js", "")]
    [InlineData("`node.exe`", "")] // a host
    [InlineData("tools/brew.js and import x from './y'", "tools/brew.js,./y")]
    public void ScriptRefs_Text_TheScriptsItNames(string text, string expected)
    {
        Assert.Equal(expected.Length == 0 ? [] : expected.Split(','),
            HarnessText.ScriptRefs(text, null).Select(r => r.Token), StringComparer.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------ absent and broken sources

    [Theory]
    [InlineData("settings-hooks")]
    [InlineData("hook-callees")]
    [InlineData("skills")]
    [InlineData("agents")]
    [InlineData("rules")]
    [InlineData("mcp-config")]
    [InlineData("claude-md")]
    [InlineData("configs")]
    public async Task Absent_Source_NoNodes_NoThrow(string parser)
    {
        var root = Directory.CreateTempSubdirectory("aghub-harness-absent-").FullName;
        try
        {
            var setup = new HarnessSetup(OptionsFor(TextRefScan.NormalizePath(root)!));
            await using var h = await GraphTestHost.CreateAsync();
            var run = await new Indexer(h.Graph, h.Ubt, [ByName(parser, setup)], [], [], [setup]).IndexAsync(
                new IndexRequest([new IndexRoot(root, h.Personal)]), ChangeContext.Hub, CancellationToken.None);
            Assert.Empty(run.Errors);
            Assert.Equal((0, 0), (run.Files, run.EdgesAdded));
            // nothing is skipped in silence: every configured root and file that is missing is listed, in the run's notes too
            Assert.Equal(11, setup.Catalog.Problems.Count);
            Assert.All(setup.Catalog.Problems, p => Assert.Contains("missing", p, StringComparison.Ordinal));
            Assert.Equal(setup.Catalog.Problems.Select(p => "harness catalog: " + p), run.Notes, StringComparer.Ordinal);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    [Fact]
    public void Registry_EnforcerNotFound_UnresolvedAsStated()
    {
        const string text =
            "// gone-guard.js   DENIES x\nmodule.exports = [\n  {\n    id: 'a',\n    enforced: true,\n    source: 'rules/no-decaf.md',\n  },\n];";
        var r = ByName("rules").Parse(new ParseInput(Home + "/cafe-tools/shared/hooks/rule-registry.js", text, 1));
        Same(["script:gone-guard.js -implements-> rule:no-decaf @4"], Edges(r));
        Assert.Contains("script:gone-guard.js 'gone-guard.js' unresolved", Nodes(r), StringComparer.Ordinal);
    }

    [Fact]
    public void Settings_WithoutHooks_NoNodes()
    {
        Assert.Empty(ByName("settings-hooks")
            .Parse(new ParseInput(Home + "/profile/settings.json", "{ \"model\": \"opus\" }", 1)).Nodes);
    }

    /// <summary>An unreadable file throws naming file and reason; the parser then reads the next file as before.</summary>
    [Theory]
    [InlineData("settings-hooks", "profile/settings.json", "{ \"hooks\": { \"Stop\": [", "not valid JSON")]
    [InlineData("settings-hooks", "profile/settings.json", "[1, 2]", "not an object")]
    [InlineData("settings-hooks", "profile/settings.json", "{ \"hooks\": { \"Stop\": { \"command\": \"x.sh\" } } }",
        "hooks.Stop is a Object, not an array")]
    [InlineData("settings-hooks", "profile/settings.json", "{ \"hooks\": { \"Stop\": [ { \"matcher\": \"x\" } ] } }",
        "has no 'hooks'")]
    [InlineData("settings-hooks", "profile/settings.json",
        "{ \"hooks\": { \"Stop\": [ { \"hooks\": [ { \"command\": \"h\", \"args\": \"run x\" } ] } ] } }",
        "'args' as a String")]
    [InlineData("settings-hooks", "cafe-tools/hookhost/hooks.manifest.json", "{ \"hooks\": [] }", "holds no hook")]
    [InlineData("settings-hooks", "cafe-tools/hookhost/hooks.manifest.json",
        "{ \"hooks\": [ { \"event\": \"Stop\" } ] }", "has no 'id'")]
    [InlineData("hook-callees", "cafe-tools/shared/milk/index.js", "MZ\0\0binary", "not a text file")]
    [InlineData("skills", "profile/skills/brew-coffee/SKILL.md", "---\nname: brew-coffee\nno end", "never closed")]
    [InlineData("agents", "profile/agents/barista.md", "---\nname: barista\n", "never closed")]
    [InlineData("rules", "profile/rules/no-decaf.md", "---\ntitle: x\n# No decaf", "never closed")]
    [InlineData("rules", "cafe-tools/shared/hooks/rule-registry.js", "module.exports = [];", "no rule row found")]
    [InlineData("rules", "cafe-tools/shared/hooks/rule-registry.js",
        "module.exports = [\n  {\n    id: 'a',\n    enforced: true,\n  },\n];", "no hook named as their enforcer")]
    [InlineData("rules", "cafe-tools/shared/hooks/rule-registry.js",
        "// guard.js   DENIES x\nmodule.exports = [\n  {\n    id: 'a',\n  },\n];",
        "none of its 1 rows reads as enforced")]
    [InlineData("mcp-config", ".claude.json", "{ \"mcpServers\": [] }", "not an object of servers")]
    [InlineData("mcp-config", ".claude.json", "{ \"projects\": 3 }", "'projects' is a Number")]
    [InlineData("claude-md", "profile/CLAUDE.md", "text\0", "not a text file")]
    [InlineData("configs", "profile/settings.json", "{ not json", "not valid JSON")]
    public void Unparseable_File_ReportsError_Continues(string parser, string relative, string text, string reason)
    {
        var p = ByName(parser);
        var path = Home + "/" + relative;
        Assert.True(p.Accepts(path));
        var good = new ParseInput(path,
            Fixture(string.Equals(relative, "profile/CLAUDE.md", StringComparison.Ordinal) ? "profile/CLAUDE.fixture.md" : relative), 1);
        var before = ByName(parser).Parse(good);
        var ex = Assert.Throws<FormatException>(() => p.Parse(new ParseInput(path, text, 1)));
        Assert.Contains(path, ex.Message, StringComparison.Ordinal);
        Assert.Contains(reason, ex.Message, StringComparison.Ordinal);
        var after = p.Parse(good);
        Assert.NotEmpty(after.Nodes); // the next file reads as before: exactly as a parser that never failed reads it
        Assert.Equal(Nodes(before), Nodes(after));
        Assert.Equal(Edges(before), Edges(after));
    }

    // ------------------------------------------------------------------------------------------------ through the Indexer

    /// <summary>One broken skill: the error names the file, every other file is indexed, and the hook walk works.</summary>
    [Fact]
    public async Task Indexer_AllParsers_BrokenFileListed_HookChainWalked()
    {
        var root = Directory.CreateTempSubdirectory("aghub-harness-").FullName;
        try
        {
            var home = CopyFixtures(root);
            Directory.CreateDirectory(Path.Combine(root, "profile", "skills", "broken"));
            await File.WriteAllTextAsync(Path.Combine(root, "profile", "skills", "broken", "SKILL.md"), "---\nname: broken\n", TestContext.Current.CancellationToken);
            var setup = new HarnessSetup(OptionsFor(home));
            await using var h = await GraphTestHost.CreateAsync();
            var run = await new Indexer(h.Graph, h.Ubt, All(setup), [], [], [setup]).IndexAsync(
                new IndexRequest([new IndexRoot(root, h.Personal)]), ChangeContext.Hub, CancellationToken.None);
            var error = Assert.Single(run.Errors);
            Assert.Contains("profile/skills/broken/SKILL.md: parser skills:", error, StringComparison.Ordinal);
            Assert.Contains("never closed", error, StringComparison.Ordinal);
            var chain = await h.Graph.NeighborsAsync(new NodeRef(NodeKinds.Hook, "PreToolUse:kettle-guard"), 3,
                [EdgeKinds.Runs], 50,
                CancellationToken.None, WalkDirection.Out);
            Assert.Equal(
                [
                    "1 cafe-tools/shared/hooks/kettle-guard.js", "2 cafe-tools/shared/hooks/lib/util.js",
                    "2 cafe-tools/shared/hooks/rule-registry.js", "2 cafe-tools/shared/steam.ps1",
                    "3 cafe-tools/shared/milk/index.js"
                ],
                chain.Select(n => $"{n.Hops} {n.Node.Ref.Key[(home.Length + 1)..]}").Order(StringComparer.Ordinal), StringComparer.Ordinal);
            var rule = await h.Graph.NeighborsAsync(new NodeRef(NodeKinds.Rule, "no-decaf"), 1, [EdgeKinds.Implements],
                50, CancellationToken.None,
                WalkDirection.In);
            Assert.Equal(
                [
                    "file:profile/rules/no-decaf.md", "script:cafe-tools/shared/hooks/kettle-guard.js"
                ], // its file, and the hook enforcing it
                rule.Select(n => $"{n.Node.Ref.Kind}:{n.Node.Ref.Key[(home.Length + 1)..]}")
                    .Order(StringComparer.Ordinal), StringComparer.Ordinal);
            // the file is its script: a file node and a script node of one path meet
            var file = await h.Graph.NeighborsAsync(new NodeRef(NodeKinds.File, home + "/cafe-tools/shared/steam.ps1"),
                1, [EdgeKinds.Implements], 50,
                CancellationToken.None, WalkDirection.Out);
            Assert.Equal(["script:cafe-tools/shared/steam.ps1"],
                file.Select(n => $"{n.Node.Ref.Kind}:{n.Node.Ref.Key[(home.Length + 1)..]}"), StringComparer.Ordinal);
            Assert.Contains(run.Notes!,
                n => n.Contains("profile/skills/broken/SKILL.md",
                    StringComparison.Ordinal)); // the catalog's problem too
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    /// <summary>The fixture setup as on a machine; returns the normalised home.</summary>
    private static string CopyFixtures(string root)
    {
        var home = TextRefScan.NormalizePath(root)!;
        foreach (var f in Directory.EnumerateFiles(Home, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(Home, f);
            var to = Path.Combine(root, relative.Replace("CLAUDE.fixture.md", "CLAUDE.md", StringComparison.Ordinal));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.WriteAllText(to, Fixture(relative, home));
        }

        return home;
    }

    // ------------------------------------------------------------------------------------------------ edge cases

    [Fact]
    public void Settings_MissingScript_UnresolvedAsStated_HomeExpanded()
    {
        var text =
            "{ \"hooks\": { \"Stop\": [ { \"hooks\": [\n { \"type\": \"command\", \"command\": \"bash ~/old/notify.sh\" },\n"
            + " { \"type\": \"command\", \"command\": \"bash " + Tmp + "/elsewhere/run.sh\" },\n"
            + " { \"type\": \"command\", \"command\": \"pwsh -File \\\"" + Tmp +
            "/Program Files/cafe/warm cup.ps1\\\"\" }\n ] } ] } }";
        var r = ByName("settings-hooks").Parse(new ParseInput(Home + "/profile/settings.json", text, 1));
        Same([
            "file:~/profile/settings.json -runs-> hook:Stop:notify @2",
            "hook:Stop:notify -runs-> script:~/old/notify.sh @2",
            "file:~/profile/settings.json -runs-> hook:Stop:run @3",
            "hook:Stop:run -runs-> script:" + Tmp + "/elsewhere/run.sh @3",
            "file:~/profile/settings.json -runs-> hook:Stop:cup @4", // a quoted path holds its spaces
            "hook:Stop:cup -runs-> script:" + Tmp + "/Program Files/cafe/warm cup.ps1 @4"
        ], Edges(r));
        Assert.Contains("script:~/old/notify.sh 'notify.sh' unresolved",
            Nodes(r), StringComparer.Ordinal); // no file: the wiring is kept, and says so
        Assert.Contains("script:" + Tmp + "/elsewhere/run.sh 'run.sh' unresolved", Nodes(r), StringComparer.Ordinal);
        Assert.Contains("script:" + Tmp + "/Program Files/cafe/warm cup.ps1 'warm cup.ps1' unresolved", Nodes(r), StringComparer.Ordinal);
    }

    [Fact]
    public void Mention_MissingScript_Dropped()
    {
        var skill = ByName("skills").Parse(new ParseInput(Home + "/profile/skills/brew-coffee/SKILL.md",
            "# x\nRun `~/old/notify.sh`, then `node " + Tmp + "/elsewhere/run.js`, then `~/profile/hooks/notify.sh`.",
            1));
        Same([
            "file:~/profile/skills/brew-coffee/SKILL.md -implements-> skill:brew-coffee @1",
            "skill:brew-coffee -names-> script:~/profile/hooks/notify.sh @2"
        ], Edges(skill)); // only the file that exists
        var script = ByName("hook-callees").Parse(new ParseInput(Home + "/cafe-tools/shared/milk/index.js",
            "require('~/old/notify.sh'); spawn('bash', ['" + Tmp + "/elsewhere/run.sh']);\nfetch('/static/app.js');",
            1));
        Assert.DoesNotContain(script.Edges,
            e => string.Equals(e.Kind, EdgeKinds.Runs, StringComparison.Ordinal)); // a call of a missing file, an URL path: no wiring
    }

    [Fact]
    public void Settings_InlineHookKey_StableWhenTheFileIsReformatted()
    {
        const string compact =
            "{\"hooks\":{\"Stop\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"jq -r .reason\"},{\"type\":\"prompt\",\"prompt\":\"Served?\"}]}]}}";
        const string spread =
            "{\r\n  \"hooks\": {\r\n    \"Stop\": [\r\n      {\r\n        \"hooks\": [\r\n          {\r\n            \"command\": \"jq -r .reason \",\r\n"
            + "            \"type\": \"command\"\r\n          },\r\n          { \"prompt\": \"Served?\", \"type\": \"prompt\" }\r\n        ]\r\n      }\r\n    ]\r\n  }\r\n}";
        var p = ByName("settings-hooks");

        string[] Keys(string text)
        {
            return
            [
                .. p.Parse(new ParseInput(Home + "/profile/settings.json", text, 1)).Edges.Select(e => e.To.Key)
                    .Order(StringComparer.Ordinal)
            ];
        }

        var keys = Keys(compact);
        Assert.Equal(2, keys.Length);
        Assert.All(keys, k => Assert.Matches("#[0-9a-f]{8}$", k));
        Assert.Equal(keys, Keys(spread)); // indentation, CRLF, key order and a trailing blank change no key
        Assert.NotEqual(keys,
            Keys(compact.Replace(".reason", ".why", StringComparison.Ordinal))); // another command is another hook
    }

    [Theory]
    [InlineData("--- \nname: foam\n---\nbody")] // blanks after the opening line
    [InlineData("---\t\r\nname: foam\r\n---\r\nbody")]
    public void FrontMatter_TrailingBlanksOnTheOpener_Read(string text)
    {
        Assert.Equal("foam", HarnessText.FrontMatter(text, "x.md")["name"]);
    }

    [Fact]
    public void ClaudeMd_OpeningThematicBreak_NoError()
    {
        var r = ByName("claude-md")
            .Parse(new ParseInput(Home + "/profile/CLAUDE.md", "---\n\nUse the brew-coffee skill.\n", 1));
        Same(["claude-md:~/profile/CLAUDE.md -names-> skill:brew-coffee @3"],
            Edges(r)); // Claude Code loads the whole file
    }

    [Fact]
    public void Agents_ModelLine_FromTheFrontMatterOnly()
    {
        var r = ByName("agents").Parse(new ParseInput(Home + "/profile/agents/taster.md",
            "---\nname: taster\n---\nmodel: the one you like\n", 1));
        Assert.Contains("agent:taster -references-> model:inherit @",
            Edges(r), StringComparer.Ordinal); // a body line is no front matter: no line
    }

    [Fact]
    public void Agents_ServersOfAProjectAndAPlugin_Referenced()
    {
        var r = ByName("agents").Parse(new ParseInput(Home + "/profile/agents/barista.md",
            "---\nname: barista\ntools: mcp__grinder__grind, mcp__plugin_latte_milk-frother__froth, mcp__milk-frother__froth\n---\n",
            1));
        Same([
            "file:~/profile/agents/barista.md -implements-> agent:barista @1",
            "agent:barista -names-> mcp-server:grinder @3", // the tool ids stand in the text too
            "agent:barista -names-> mcp-server:plugin_latte_milk-frother @3",
            "agent:barista -references-> mcp-server:grinder @3", // the project root's .mcp.json
            "agent:barista -references-> mcp-server:plugin_latte_milk-frother @3", // the plugin's, as Claude Code names its tools
            "agent:barista -references-> model:inherit @" // the plugin's server under its bare name is no server
        ], Edges(r));
    }

    [Fact]
    public void Catalog_NeverRead_ParserThrows()
    {
        var setup = new HarnessSetup(OptionsFor(Home));
        Assert.False(setup.IsRead);
        var ex = Assert.Throws<InvalidOperationException>(() => new SkillsParser(setup).Parse(
            new ParseInput(Home + "/profile/skills/brew-coffee/SKILL.md", "# x", 1)));
        Assert.Contains("never read", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Covers_TheConfiguredRootsAndFiles()
    {
        Assert.True(Setup.Covers(Home + "/profile/skills/foam/SKILL.md"));
        Assert.True(Setup.Covers(Home + "/profile/skills")); // the root itself (created, deleted)
        Assert.True(Setup.Covers(Home + "/cafe-tools/shared/new.js"));
        Assert.True(Setup.Covers(Home + "/.claude.json"));
        Assert.True(Setup.Covers(Home + "/projects/espresso/.mcp.json"));
        Assert.True(Setup.Covers(Home + "/plugins/latte/.mcp.json"));
        Assert.False(Setup.Covers(Home + "/projects/espresso/src/app.js"));
        Assert.False(Setup.Covers(Home + "/profile/notes.md"));
    }

    /// <summary>A watcher batch touching a configured root takes a new snapshot before it parses.</summary>
    [Fact]
    public async Task Indexer_BatchTouchingARoot_RefreshesTheCatalog()
    {
        var root = Directory.CreateTempSubdirectory("aghub-harness-refresh-").FullName;
        try
        {
            var home = CopyFixtures(root);
            Directory.CreateDirectory(Path.Combine(root, "cafe-tools", "shared", "node_modules", "left-pad"));
            await File.WriteAllTextAsync(Path.Combine(root, "cafe-tools", "shared", "node_modules", "left-pad", "index.js"),
                "module.exports = 1;", TestContext.Current.CancellationToken);
            var setup = new HarnessSetup(OptionsFor(home));
            await using var h = await GraphTestHost.CreateAsync();
            var indexer = new Indexer(h.Graph, h.Ubt, All(setup), [], [], [setup]);
            var roots = new[] { new IndexRoot(root, h.Personal) };
            var full = await indexer.IndexAsync(new IndexRequest(roots), ChangeContext.Hub, CancellationToken.None);
            Assert.Empty(full.Errors);
            Assert.Null(
                setup.Catalog.FileOf(home + "/cafe-tools/shared/node_modules/left-pad/index.js")); // not entered
            var first = setup.Catalog;
            Assert.DoesNotContain("foam", first.Skills);
            // a batch elsewhere: the same snapshot
            await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "x", TestContext.Current.CancellationToken);
            await indexer.IndexAsync(new IndexRequest(roots, [Path.Combine(root, "notes.txt")]), ChangeContext.Hub,
                CancellationToken.None);
            Assert.Same(first, setup.Catalog);
            // a new skill, and a rule naming it, in one batch
            Directory.CreateDirectory(Path.Combine(root, "profile", "skills", "foam"));
            await File.WriteAllTextAsync(Path.Combine(root, "profile", "skills", "foam", "SKILL.md"), "---\nname: foam\n---\n", TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(root, "profile", "rules", "no-decaf.md"),
                "# No decaf\n\nUse the foam skill.\n", TestContext.Current.CancellationToken);
            Directory.CreateDirectory(Path.Combine(root, "profile", "skills", "broken"));
            await File.WriteAllTextAsync(Path.Combine(root, "profile", "skills", "broken", "SKILL.md"), "---\nname: broken\n", TestContext.Current.CancellationToken);
            var batch = await indexer.IndexAsync(new IndexRequest(roots,
                [
                    Path.Combine(root, "profile", "skills", "foam", "SKILL.md"),
                    Path.Combine(root, "profile", "rules", "no-decaf.md")
                ]),
                ChangeContext.Hub, CancellationToken.None);
            Assert.NotSame(first, setup.Catalog);
            Assert.Contains("foam", setup.Catalog.Skills);
            Assert.Contains(batch.Notes!,
                n => n.StartsWith("harness catalog: ", StringComparison.Ordinal) &&
                     n.Contains("broken", StringComparison.Ordinal));
            var named = await h.Graph.NeighborsAsync(new NodeRef(NodeKinds.Skill, "foam"), 1, [EdgeKinds.Names], 50,
                CancellationToken.None,
                WalkDirection.In);
            Assert.Equal(["rule:no-decaf"], named.Select(n => $"{n.Node.Ref.Kind}:{n.Node.Ref.Key}"), StringComparer.Ordinal);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    /// <summary>Index root and configured root differ in case on Windows: the script is still one node.</summary>
    [Fact]
    public void HookCallees_IndexSpellingDiffersFromTheCatalog_OneScriptNode()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "paths differ only in case on Windows; on Linux they are two files");
        var indexSpelling = Home.ToUpperInvariant() + "/cafe-tools/shared/steam.ps1";
        var r = ByName("hook-callees").Parse(new ParseInput(indexSpelling,
            File.ReadAllText(Path.Combine(Home, "cafe-tools/shared/steam.ps1")), 1));
        var self = Assert.Single(r.Nodes, n => string.Equals(n.Ref.Kind, NodeKinds.Script, StringComparison.Ordinal) && n.IsUnresolved == false);
        Assert.Equal(Setup.Catalog.FileOf(indexSpelling),
            self.Ref.Key); // the catalog's spelling, as the hooks' edges to it use
        Assert.Contains(r.Edges,
            e => string.Equals(e.Kind, EdgeKinds.Implements, StringComparison.Ordinal) && string.Equals(e.From.Key, HarnessText.Norm(indexSpelling), StringComparison.Ordinal) && e.To == self.Ref);
    }

    /// <summary>
    ///     A 2 MB script parses in linear time: a pattern that rescans from every position would pass
    ///     <see cref="ParseLimits.MatchTimeout" /> and throw.
    /// </summary>
    [Fact]
    public void HookCallees_TwoMegabyteScript_ParsesWithinTheMatchTimeout()
    {
        var text = new StringBuilder();
        while (text.Length < 1024 * 1024)
            text.Append("const util = require('./lib/util'); // see https://example.com/a/b/c.js and lib/x.js\n");
        text.Append('a', 512 * 1024).Append('\n')
            .Append(string.Concat(Enumerable.Repeat("a/b.c-d_e~f$g%h{i}j:k.", 20000))).Append('\n');
        var r = ByName("hook-callees")
            .Parse(new ParseInput(Home + "/cafe-tools/shared/hooks/kettle-guard.js", text.ToString(), 1));
        Assert.Contains(r.Edges,
            e => string.Equals(e.Kind, EdgeKinds.Runs, StringComparison.Ordinal) && e.To.Key.EndsWith("/lib/util.js", StringComparison.Ordinal));
    }
}
