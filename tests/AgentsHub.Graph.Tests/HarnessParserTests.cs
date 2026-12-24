using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     The harness parsers over the invented setup under <c>Fixtures/harness/home</c>. The instruction file is stored as
///     <c>CLAUDE.fixture.md</c> so no agent loads it, and is parsed as <c>CLAUDE.md</c>. Keys print the fixture home as
///     <c>~</c>, hashes as <c>#hash</c>; <c>{{HOME}}</c> in a fixture is replaced by the fixture home.
/// </summary>
public sealed partial class HarnessParserTests
{
    private static readonly string Home =
        TextRefScan.NormalizePath(Path.Combine(AppContext.BaseDirectory, "Fixtures", "harness", "home"))!;

    private static readonly string Tmp = TextRefScan.NormalizePath(Path.GetTempPath())!;

    private static readonly HarnessSetup Setup = Read(new HarnessSetup(OptionsFor(Home)));

    /// <summary>Replaces <c>{home}</c> and <c>{tmp}</c>.</summary>
    private static string Placed(string text)
    {
        return text.Replace("{home}", Home, StringComparison.Ordinal).Replace("{tmp}", Tmp, StringComparison.Ordinal);
    }

    /// <summary>Replaces <c>{{HOME}}</c> with the fixture home.</summary>
    private static string Fixture(string relative, string? home = null)
    {
        return File.ReadAllText(Path.Combine(Home, relative))
            .Replace("{{HOME}}", home ?? Home, StringComparison.Ordinal);
    }

    private static string Resolution(bool? unresolved)
    {
        return unresolved switch { true => " unresolved", false => " resolved", null => "" };
    }

    [GeneratedRegex("#[0-9a-f]{8}$", RegexOptions.None, 1000)]
    private static partial Regex HashSuffix();

    private static HarnessOptions OptionsFor(string home)
    {
        return new HarnessOptions(
            home,
            home + "/cafe-tools",
            "shared",
            [home + "/profile/settings.json"],
            [home + "/cafe-tools/hookhost/hooks.manifest.json"],
            new HookHostShape("run", "event", "--member", "brewhost",
                ["hook-timer"]),
            [home + "/profile/hooks"],
            [home + "/profile/skills"],
            [home + "/profile/agents"],
            ["cell"],
            [home + "/profile/rules"],
            home + "/cafe-tools/shared/hooks/rule-registry.js",
            [home + "/.claude.json"],
            [home + "/projects/espresso"],
            [new HarnessPlugin("latte", home + "/plugins/latte")]);
    }

    /// <summary>With the first snapshot taken, as the Indexer does before a run.</summary>
    private static HarnessSetup Read(HarnessSetup setup)
    {
        _ = setup.Refresh();
        return setup;
    }

    private static IGraphParser[] All(HarnessSetup s)
    {
        return
        [
            new SettingsHooksParser(s), new HookCalleesParser(s), new SkillsParser(s), new AgentsParser(s),
            new RulesParser(s),
            new McpConfigParser(s), new ClaudeMdParser(s), new ConfigsParser(s)
        ];
    }

    private static IGraphParser ByName(string name, HarnessSetup? s = null)
    {
        return All(s ?? Setup).Single(p => string.Equals(p.Name, name, StringComparison.Ordinal));
    }

    private static string Show(NodeRef r)
    {
        return HashSuffix().Replace($"{r.Kind}:{r.Key.Replace(Home, "~", StringComparison.Ordinal)}", "#hash");
    }

    /// <summary><paramref name="parsedAs" /> is the path the parser sees when it differs from the stored one.</summary>
    private static ParseResult Parse(string parser, string relative, string? parsedAs = null)
    {
        var p = ByName(parser);
        var path = Home + "/" + (parsedAs ?? relative);
        Assert.True(p.Accepts(path), $"{parser} accepts {path}");
        return p.Parse(new ParseInput(path, Fixture(relative), 1));
    }

    private static string[] Edges(ParseResult r)
    {
        return
        [
            .. r.Edges.Select(e => $"{Show(e.From)} -{e.Kind}-> {Show(e.To)} @{e.Line}").Order(StringComparer.Ordinal)
        ];
    }

    private static string[] Nodes(ParseResult r)
    {
        return
        [
            .. r.Nodes.Select(n =>
                    $"{Show(n.Ref)} '{n.Label}'{Resolution(n.IsUnresolved)}")
                .Order(StringComparer.Ordinal)
        ];
    }

    private static void Same(string[] expected, string[] actual)
    {
        Assert.True(expected.Order(StringComparer.Ordinal).SequenceEqual(actual, StringComparer.Ordinal),
            "actual:\n" + string.Join('\n', actual));
    }

    // ------------------------------------------------------------------------------------------------ one fixture per parser

    [Fact]
    public void SettingsHooks_Settings_HooksAndTheScriptsTheyRun()
    {
        var r = Parse("settings-hooks", "profile/settings.json");
        Same([
            "file:~/profile/settings.json -runs-> hook:PreToolUse:kettle-guard @8", // the host's `run <id>`
            "file:~/profile/settings.json -runs-> hook:PreToolUse:steam @9", // the wrapper is skipped, the script behind it is the hook
            "hook:PreToolUse:steam -runs-> script:~/cafe-tools/shared/steam.ps1 @9",
            "file:~/profile/settings.json -runs-> hook:PreToolUse:cup-check @15", // the host's `event` call: every member (kettle-guard once)
            "file:~/profile/settings.json -runs-> hook:Stop:notify @22",
            "hook:Stop:notify -runs-> script:~/profile/hooks/notify.sh @22",
            "file:~/profile/settings.json -runs-> hook:Stop:lint @23",
            "hook:Stop:lint -runs-> script:$CLAUDE_PROJECT_DIR/.claude/hooks/lint.sh @23", // a variable: kept as stated, unresolved
            "file:~/profile/settings.json -runs-> hook:Stop:jq#hash @24", // an inline command: its executable
            "file:~/profile/settings.json -runs-> hook:Stop:prompt#hash @25", // another type than command: its type
            "file:~/profile/settings.json -runs-> hook:Stop:milk-temp @26" // the manifest's foreign hook, by its command (trimmed)
        ], Edges(r));
        Same([
            "hook:PreToolUse:cup-check 'cup-check'", "hook:PreToolUse:kettle-guard 'kettle-guard'",
            "hook:PreToolUse:steam 'steam'",
            "hook:Stop:jq#hash 'jq'", "hook:Stop:lint 'lint'", "hook:Stop:milk-temp 'milk-temp'",
            "hook:Stop:notify 'notify'", "hook:Stop:prompt#hash 'prompt'",
            "script:$CLAUDE_PROJECT_DIR/.claude/hooks/lint.sh 'lint.sh' unresolved",
            "script:~/cafe-tools/shared/steam.ps1 'steam.ps1'",
            "script:~/profile/hooks/notify.sh 'notify.sh'"
        ], Nodes(r));
    }

    [Fact]
    public void SettingsHooks_Manifest_HooksAndTheirScripts()
    {
        var r = Parse("settings-hooks", "cafe-tools/hookhost/hooks.manifest.json");
        Same([
            "file:~/cafe-tools/hookhost/hooks.manifest.json -implements-> hook:PreToolUse:kettle-guard @5",
            "hook:PreToolUse:kettle-guard -runs-> script:~/cafe-tools/shared/hooks/kettle-guard.js @5",
            "file:~/cafe-tools/hookhost/hooks.manifest.json -implements-> hook:PreToolUse:cup-check @6", // the id's @Event suffix dropped
            "hook:PreToolUse:cup-check -runs-> script:~/cafe-tools/shared/hooks/cup-check.js @6", // relative to the manifest
            "file:~/cafe-tools/hookhost/hooks.manifest.json -implements-> hook:Stop:late-order @7", // no script, no runs edge
            "file:~/cafe-tools/hookhost/hooks.manifest.json -implements-> hook:Stop:milk-temp @8" // foreign: the settings wire it by its command
        ], Edges(r));
    }

    [Fact]
    public void HookCallees_EachScript_WhatItCalls()
    {
        Same([
            "file:~/cafe-tools/shared/hooks/kettle-guard.js -implements-> script:~/cafe-tools/shared/hooks/kettle-guard.js @1", // the file is the script
            "script:~/cafe-tools/shared/hooks/kettle-guard.js -runs-> script:~/cafe-tools/shared/hooks/lib/util.js @4", // require('./lib/util') + .js
            "script:~/cafe-tools/shared/hooks/kettle-guard.js -runs-> script:~/cafe-tools/shared/hooks/rule-registry.js @5",
            "script:~/cafe-tools/shared/hooks/kettle-guard.js -runs-> script:~/cafe-tools/shared/steam.ps1 @6" // a path call; found in the shared tier
        ], Edges(Parse("hook-callees", "cafe-tools/shared/hooks/kettle-guard.js"))); // the URL and the bare name in a comment state nothing
        Same([
                "file:~/cafe-tools/shared/hooks/lib/util.js -implements-> script:~/cafe-tools/shared/hooks/lib/util.js @1",
                "script:~/cafe-tools/shared/hooks/lib/util.js -runs-> script:~/cafe-tools/shared/milk/index.js @2"
            ], // ../../milk + /index.js
            Edges(Parse("hook-callees", "cafe-tools/shared/hooks/lib/util.js")));
        Same([
                "file:~/cafe-tools/shared/steam.ps1 -implements-> script:~/cafe-tools/shared/steam.ps1 @1",
                "script:~/cafe-tools/shared/steam.ps1 -runs-> script:~/cafe-tools/shared/milk/index.js @2"
            ], // $PSScriptRoot\..; a missing helper dropped
            Edges(Parse("hook-callees", "cafe-tools/shared/steam.ps1")));
        Same([
                "file:~/profile/hooks/notify.sh -implements-> script:~/profile/hooks/notify.sh @1",
                "script:~/profile/hooks/notify.sh -runs-> script:~/cafe-tools/shared/milk/index.js @3"
            ], // ~/cafe-tools: the tools root by its name
            Edges(Parse("hook-callees", "profile/hooks/notify.sh")));
        var leaf = Parse("hook-callees", "cafe-tools/shared/milk/index.js");
        Assert.DoesNotContain(leaf.Edges, e => string.Equals(e.Kind, EdgeKinds.Runs, StringComparison.Ordinal)); // it calls nothing
        Same(["file:~/cafe-tools/shared/milk/index.js -implements-> script:~/cafe-tools/shared/milk/index.js @1"],
            Edges(leaf));
        Same(["script:~/cafe-tools/shared/milk/index.js 'index.js' resolved"],
            Nodes(leaf)); // the script says it exists
    }

    [Fact]
    public void HookCallees_AcceptsScriptsUnderItsRootsOnly()
    {
        var p = ByName("hook-callees");
        Assert.True(p.Accepts(Home + "/cafe-tools/shared/hooks/rule-registry.js"));
        Assert.False(p.Accepts(Home +
                               "/cafe-tools/shared/hooks/kettle-guard.test.js")); // a test names what it exercises
        Assert.False(p.Accepts(Home + "/cafe-tools/archive/old.js"));
        Assert.False(p.Accepts(Home + "/cafe-tools/hookhost/hooks.manifest.json"));
        Assert.False(p.Accepts(Home + "/projects/espresso/build.js")); // under no script root
        foreach (var dir in (string[])
                 [".venv/lib", "venv", "tool/site-packages/x", "__pycache__", "dist", "node_modules/left-pad"])
            Assert.False(p.Accepts($"{Home}/cafe-tools/{dir}/x.py"),
                dir); // an environment or a build's output: no script of the owner
    }

    [Fact]
    public void Skills_SkillFile_ItsSkillAndWhatItNames()
    {
        Same([
            "file:~/profile/skills/brew-coffee/SKILL.md -implements-> skill:brew-coffee @1",
            "skill:brew-coffee -names-> skill:grind-beans @8",
            "skill:brew-coffee -names-> rule:no-decaf @9",
            "skill:brew-coffee -names-> agent:taster @10", // "the barista makes" names no agent
            "skill:brew-coffee -names-> script:~/cafe-tools/shared/steam.ps1 @11", // backticked bare name, looked up in the tools tree
            "skill:brew-coffee -names-> mcp-server:order-board @12" // itself and /latte-art (no such skill) are no edges
        ], Edges(Parse("skills", "profile/skills/brew-coffee/SKILL.md")));
        Same([ // no name in the front matter: the folder's
            "file:~/profile/skills/grind-beans/SKILL.md -implements-> skill:grind-beans @1",
            "skill:grind-beans -names-> skill:brew-coffee @4"
        ], Edges(Parse("skills", "profile/skills/grind-beans/SKILL.md")));
    }

    [Fact]
    public void Agents_AgentFile_NamesToolsAndModel()
    {
        Same([
            "file:~/profile/agents/barista.md -implements-> agent:barista @1",
            "agent:barista -names-> mcp-server:order-board @4", // its tool id in the text
            "agent:barista -names-> skill:brew-coffee @8",
            "agent:barista -names-> agent:taster @8", // "taster cell": a configured kind word
            "agent:barista -names-> rule:clean-cups @9",
            "agent:barista -references-> mcp-server:order-board @4", // the tool list; mcp__unknown is no server of the catalog
            "agent:barista -references-> tool:Read @4",
            "agent:barista -references-> tool:Bash @4", // Bash(git:*): its argument dropped
            "agent:barista -references-> tool:Edit @4",
            "agent:barista -references-> model:opus @5"
        ], Edges(Parse("agents", "profile/agents/barista.md")));
        Same([ // no front matter: the file's name, the inherited model
            "file:~/profile/agents/taster.md -implements-> agent:taster @1",
            "agent:taster -names-> agent:barista @3",
            "agent:taster -references-> model:inherit @"
        ], Edges(Parse("agents", "profile/agents/taster.md")));
    }

    [Fact]
    public void Rules_RuleFilesAndTheRegistry()
    {
        Same([
            "file:~/profile/rules/no-decaf.md -implements-> rule:no-decaf @1",
            "rule:no-decaf -names-> script:~/cafe-tools/shared/hooks/kettle-guard.js @3",
            "rule:no-decaf -names-> agent:barista @4"
        ], Edges(Parse("rules", "profile/rules/no-decaf.md")));
        Same([
            "file:~/profile/rules/clean-cups.md -implements-> rule:clean-cups @1",
            "rule:clean-cups -names-> rule:no-decaf @3"
        ], Edges(Parse("rules", "profile/rules/clean-cups.md")));
        Same([ // a gate and a note; the shadow row, the counted row and the gate naming no file give no edge
            "script:~/cafe-tools/shared/hooks/kettle-guard.js -implements-> rule:no-decaf @5",
            "script:~/cafe-tools/shared/hooks/kettle-guard.js -implements-> rule:clean-cups @12"
        ], Edges(Parse("rules", "cafe-tools/shared/hooks/rule-registry.js")));
    }

    [Fact]
    public void McpConfig_UserProjectAndPluginServers()
    {
        var r = Parse("mcp-config", ".claude.json");
        Same([
            "file:~/.claude.json -implements-> mcp-server:bean-stock @5",
            "repo:~/projects/espresso -references-> mcp-server:bean-stock @5",
            "file:~/.claude.json -implements-> mcp-server:order-board @11"
        ], Edges(r));
        Assert.Contains("repo:~/projects/espresso 'espresso'", Nodes(r), StringComparer.Ordinal);
        Same([ // a project root's .mcp.json: the project's server, on the same repo node
            "file:~/projects/espresso/.mcp.json -implements-> mcp-server:grinder @3",
            "repo:~/projects/espresso -references-> mcp-server:grinder @3"
        ], Edges(Parse("mcp-config", "projects/espresso/.mcp.json")));
        var plugin = Parse("mcp-config", "plugins/latte/.mcp.json"); // a plugin's server: keyed as its tools name it
        Same(["file:~/plugins/latte/.mcp.json -implements-> mcp-server:plugin_latte_milk-frother @3"], Edges(plugin));
        Same(["mcp-server:plugin_latte_milk-frother 'latte:milk-frother'"], Nodes(plugin));
    }

    [Fact]
    public void McpConfig_PluginServer_NamedLikeAUserServer_TwoNodes()
    {
        var r = ByName("mcp-config").Parse(new ParseInput(Home + "/plugins/latte/.mcp.json",
            "{ \"order-board\": { \"command\": \"x\" } }", 1));
        Same(["file:~/plugins/latte/.mcp.json -implements-> mcp-server:plugin_latte_order-board @1"],
            Edges(r)); // not the user's order-board
    }

    [Fact]
    public void McpConfig_DuplicateAndEmptyServers_EachOnItsOwnLine()
    {
        const string text =
            "{\n  \"mcpServers\": {\n    \"a\": { \"env\": {} },\n    \"b\": {},\n    \"c\": { \"env\": {} },\n    \"d\": { \"env\": {} }\n  }\n}";
        var r = ByName("mcp-config").Parse(new ParseInput(Home + "/.claude.json", text, 1));
        Same([
            "file:~/.claude.json -implements-> mcp-server:a @3", "file:~/.claude.json -implements-> mcp-server:b @4",
            "file:~/.claude.json -implements-> mcp-server:c @5", "file:~/.claude.json -implements-> mcp-server:d @6"
        ], Edges(r));
    }

    [Fact]
    public void Accepts_OnlyWhereClaudeCodeReadsTheFile()
    {
        Assert.False(ByName("skills")
            .Accepts(Home + "/profile/skills/brew-coffee/sub/SKILL.md")); // a nested folder holds no skill
        Assert.False(ByName("skills").Accepts(Home + "/profile/skills/SKILL.md")); // the root itself is no skill folder
        Assert.False(ByName("skills").Accepts(Home + "/profile/skills/brew-coffee/README.md"));
        Assert.False(ByName("agents")
            .Accepts(Home + "/profile/agents/old/barista.md")); // one file per agent, directly in the root
        Assert.False(ByName("rules").Accepts(Home + "/profile/rules/drafts/no-milk.md"));
        var mcp = ByName("mcp-config");
        Assert.False(
            mcp.Accepts(Home +
                        "/projects/espresso/tests/.mcp.json")); // Claude Code reads a project's root .mcp.json only
        Assert.False(mcp.Accepts(Home + "/projects/other/.mcp.json")); // no configured project root
        Assert.False(mcp.Accepts(Home + "/plugins/latte/sub/.mcp.json"));
        Assert.True(mcp.Accepts(Home + "/projects/espresso/.mcp.json"));
    }

    [Fact]
    public void ClaudeMd_NamesAndImports()
    {
        var r = Parse("claude-md", "profile/CLAUDE.fixture.md", "profile/CLAUDE.md");
        Same([
            "claude-md:~/profile/CLAUDE.md -references-> file:~/profile/rules-summary.md @3",
            "claude-md:~/profile/CLAUDE.md -references-> file:~/profile/rules/no-decaf.md @4", // @~/: the configured home
            "claude-md:~/profile/CLAUDE.md -names-> rule:no-decaf @4",
            "claude-md:~/profile/CLAUDE.md -references-> file:~/profile/docs/menu.md @5", // an e-mail and an @mention import nothing
            "claude-md:~/profile/CLAUDE.md -names-> skill:brew-coffee @6" // an import in code is none
        ], Edges(r));
        Assert.Contains("claude-md:~/profile/CLAUDE.md 'profile/CLAUDE.md'", Nodes(r), StringComparer.Ordinal);
    }

    /// <summary>A configured settings file gives one <c>config</c> node keyed by its path, labelled folder/file.</summary>
    [Fact]
    public void Configs_SettingsFile_ImplementsAConfigNode()
    {
        var r = Parse("configs", "profile/settings.json");

        Same(["file:~/profile/settings.json -implements-> config:~/profile/settings.json @1"], Edges(r));
        Assert.Equal(["config:~/profile/settings.json 'profile/settings.json'"], Nodes(r));
    }

    /// <summary><c>configs</c> accepts settings, the hook manifest and MCP configurations, nothing else.</summary>
    [Theory]
    [InlineData("profile/settings.json", true)]
    [InlineData("cafe-tools/hookhost/hooks.manifest.json", true)]
    [InlineData(".claude.json", true)]
    [InlineData("projects/espresso/.mcp.json", true)]
    [InlineData("plugins/latte/.mcp.json", true)]
    [InlineData("projects/other/.mcp.json", false)]
    [InlineData("profile/other-settings.json", false)]
    [InlineData("cafe-tools/shared/hooks/rule-registry.js", false)]
    [InlineData("profile/skills/brew-coffee/SKILL.md", false)]
    public void Configs_Accepts_OnlyTheConfiguredConfigurationFiles(string relative, bool expected)
    {
        Assert.Equal(expected, ByName("configs").Accepts(Home + "/" + relative));
    }

    [Fact]
    public void Catalog_ReadsNamesAndFilesFromTheRoots()
    {
        var c = Setup.Catalog;
        Assert.Equal(["brew-coffee", "grind-beans"], c.Skills.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(["barista", "taster"], c.Agents.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(["clean-cups", "no-decaf"], c.Rules.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(["bean-stock", "grinder", "order-board", "plugin_latte_milk-frother"],
            c.McpServers.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Empty(c.Problems);
        Assert.NotNull(c.FileOf(Home + "/cafe-tools/shared/milk/index.js"));
        Assert.Null(c.FileOf(Home + "/cafe-tools/shared/hooks/kettle-guard.test.js")); // a test names what it exercises
        Assert.Equal("milk-temp", c.ForeignHookOf("Stop", "  milk-thermo --max 65"));
        Assert.Null(c.ForeignHookOf("PreToolUse", "milk-thermo --max 65")); // another event
    }

    [Theory]
    [InlineData("./lib/util", "~/cafe-tools/shared/hooks/lib/util.js")] // + .js
    [InlineData("../milk", "~/cafe-tools/shared/milk/index.js")] // + /index.js
    [InlineData("$PSScriptRoot\\lib\\util.js",
        "~/cafe-tools/shared/hooks/lib/util.js")] // a PowerShell path on any system
    [InlineData("${PSScriptRoot}/cup-check.js", "~/cafe-tools/shared/hooks/cup-check.js")]
    [InlineData("\"~/cafe-tools/shared/steam.ps1\"", "~/cafe-tools/shared/steam.ps1")]
    [InlineData("$HOME/profile/hooks/notify.sh", "~/profile/hooks/notify.sh")]
    [InlineData("%USERPROFILE%/profile/hooks/notify.sh", "~/profile/hooks/notify.sh")]
    [InlineData("{tmp}/elsewhere/cafe-tools/shared/steam.ps1",
        "~/cafe-tools/shared/steam.ps1")] // the tools root by its folder's name
    [InlineData("{tmp}/elsewhere/run.sh",
        null)] // absolute and no file of the catalog: nothing (the caller keeps a wiring as stated)
    [InlineData("{home}/profile/hooks/notify.sh", "~/profile/hooks/notify.sh")] // absolute and a file of the catalog
    [InlineData("$CLAUDE_PROJECT_DIR/x.sh", null)] // a variable the parser cannot expand
    [InlineData("missing.js", null)]
    [InlineData("devcafe-tools/shared/steam.ps1", null)] // the root's name must start a path segment
    public void Resolve_Token_TheFileItNamesOrNull(string token, string? expected)
    {
        var from = Home + "/cafe-tools/shared/hooks/kettle-guard.js";
        var file = HarnessText.Resolve(Placed(token), from, Setup.Options, Setup.Catalog);
        Assert.Equal(expected, file?.Replace(Home, "~", StringComparison.Ordinal));
    }

    [Fact]
    public void Resolve_FromMarkdown_NeverRelativeToTheFile()
    {
        var from = Home + "/cafe-tools/shared/hooks/notes.md";
        Assert.Null(HarnessText.Resolve("./lib/util.js", from, Setup.Options, Setup.Catalog));
        Assert.Null(HarnessText.Resolve("cup-check.js", from, Setup.Options,
            Setup.Catalog)); // only the tools root and its shared tier
    }
}
