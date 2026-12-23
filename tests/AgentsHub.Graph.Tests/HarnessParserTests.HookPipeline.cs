using System.Text.RegularExpressions;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     The hook pipeline's attributes. Firing order inside an event: the manifest's hooks in manifest order, then settings
///     entries outside the manifest in file order; the registry gives the enforcer its effect and rules.
/// </summary>
public sealed partial class HarnessParserTests
{
    private const string JsRegistry = """
                                      // The registry.
                                      //
                                      //   trap-guard.js      DENIES the rows marked `enforced`
                                      //   audit.js           COUNTS them
                                      const RULES = [
                                        {
                                          id: 'pipe-exit',
                                          enforced: true,
                                          tools: ['Bash', 'PowerShell'],
                                          source: '~/.claude/CLAUDE.md, Shell',
                                          what: 'the last command\'s status after a pipe',
                                          detect({ cmd }) { return null; },
                                        },
                                        {
                                          id: 'soft-note',
                                          enforced: true,
                                          mainMode: 'note',
                                          cellMode: 'inject',
                                          tools: /^mcp__x__/,
                                          source: '~/.claude/rules/traps.md',
                                          what: "a note",
                                        },
                                        {
                                          id: 'only-counted',
                                          enforced: false,
                                          tools: ['Edit'],
                                          source: 'a team decision',
                                          what: 'counted',
                                        },
                                        {
                                          id: 'measured',
                                          enforced: false,
                                          shadow: true,
                                          tools: ['Bash'],
                                          source: '~/.claude/rules/traps.md, second part',
                                          what: 'in shadow',
                                        },
                                      ];

                                      """;

    private static Dictionary<string, string> AttrsOf(params ParseResult[] results)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var r in results)
            foreach (var a in r.Attrs ?? [])
                map.Add(Show(a.Node), $"{AttrJson.Canonical(a.Json)} @{a.Line}");
        return map;
    }

    private static ParseResult[] PipelineSlots(HarnessSetup? s = null, string? home = null)
    {
        var h = home ?? Home;
        var p = ByName("settings-hooks", s);
        return
        [
            .. new[] { "/cafe-tools/hookhost/hooks.manifest.json", "/profile/settings.json" }
                .Select(f => p.Parse(new ParseInput(h + f, File.ReadAllText(h + f), 1)))
        ];
    }

    [Fact]
    public void Hooks_OrderPerEvent_AsInTheFile()
    {
        var attrs = AttrsOf(PipelineSlots());
        // firing order: the manifest's hooks in manifest order, then the settings entries outside the manifest in file order
        Assert.Equal(
            [
                "hook:PreToolUse:cup-check 2", "hook:PreToolUse:kettle-guard 1", "hook:PreToolUse:steam 3",
                "hook:Stop:jq#hash 5", "hook:Stop:late-order 1", "hook:Stop:lint 4", "hook:Stop:milk-temp 2",
                "hook:Stop:notify 3",
                "hook:Stop:prompt#hash 6"
            ],
            attrs.Select(a => $"{a.Key} {OrderOf(a.Value)}").Order(StringComparer.Ordinal));
        Assert.All(attrs,
            a => Assert.Contains($"\"event\":\"{a.Key.Split(':')[1]}\"", a.Value, StringComparison.Ordinal));
    }

    private static string OrderOf(string attr)
    {
        return Regex.Match(attr, "\"order\":(\\d+)").Groups[1].Value;
    }

    [Fact]
    public void Hooks_MatcherAndBudget()
    {
        var attrs = AttrsOf(PipelineSlots());
        Assert.Equal( // the manifest's matcher group and deadline; the host's implementation kind
            "{\"budgetMs\":5000,\"event\":\"PreToolUse\",\"failPolicy\":\"closed\",\"impl\":\"host\",\"implKind\":\"cs\",\"matcher\":\"Bash\",\"order\":1} @5",
            attrs["hook:PreToolUse:kettle-guard"]);
        Assert.Equal(
            "{\"budgetMs\":3000,\"event\":\"PreToolUse\",\"failPolicy\":\"open\",\"impl\":\"host\",\"implKind\":\"jint\",\"matcher\":\"Edit|Write\",\"order\":2} @6",
            attrs["hook:PreToolUse:cup-check"]);
        Assert.Equal("{\"event\":\"Stop\",\"impl\":\"host\",\"implKind\":\"cs\",\"order\":1} @7",
            attrs["hook:Stop:late-order"]); // no group: all tools
        Assert.Equal("{\"event\":\"Stop\",\"impl\":\"command\",\"implKind\":\"foreign\",\"order\":2} @8",
            attrs["hook:Stop:milk-temp"]);
        Assert.Equal( // outside the manifest: the settings group's matcher, no deadline
            "{\"event\":\"PreToolUse\",\"impl\":\"script\",\"implKind\":\"script\",\"matcher\":\"Bash\",\"order\":3,\"scope\":\"unknown\"} @9",
            attrs["hook:PreToolUse:steam"]);
        Assert.Equal(
            "{\"event\":\"Stop\",\"impl\":\"script\",\"implKind\":\"script\",\"order\":3,\"scope\":\"unknown\"} @22",
            attrs["hook:Stop:notify"]);
        Assert.Equal(
            "{\"event\":\"Stop\",\"impl\":\"command\",\"implKind\":\"shell\",\"order\":5,\"scope\":\"unknown\"} @24",
            attrs["hook:Stop:jq#hash"]);
    }

    [Fact]
    public void Hooks_Effect_FromTheRegistry()
    {
        var r = Parse("rules", "cafe-tools/shared/hooks/rule-registry.js");
        // the hook named as the enforcer: its effect (a gate among its rows: it blocks) and its enforced rows; shadow and counted rows enforce nothing
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["hook:PreToolUse:kettle-guard"] =
                    "{\"effect\":\"gate\",\"rules\":[{\"effect\":\"gate\",\"id\":\"no-decaf\",\"line\":5},"
                    + "{\"effect\":\"note\",\"id\":\"cup-note\",\"line\":12},{\"effect\":\"gate\",\"id\":\"queue-order\",\"line\":32}]} @1"
            },
            AttrsOf(r));
        Assert.Contains("hook:PreToolUse:kettle-guard 'kettle-guard'", Nodes(r));
        // a rule file carries no attribute row (the Indexer and the push write its slot with none)
        Assert.Empty(Parse("rules", "profile/rules/no-decaf.md").Attrs ?? []);
    }

    [Fact]
    public void Hooks_Count_EqualsSettingsEntries()
    {
        // the count: the manifest's hooks (4) + the settings entries outside the manifest (5); every hook node one row
        var slots = PipelineSlots();
        var attrs = AttrsOf(slots);
        Assert.Equal(9, attrs.Count);
        var hooks = slots.SelectMany(s => s.Nodes).Where(n => n.Ref.Kind == "hook").Select(n => Show(n.Ref))
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(hooks.Order(StringComparer.Ordinal), attrs.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Hooks_UnknownImplementation_IsACommand_TheManifestWordKept()
    {
        // an implementation kind without a known name is shown as written: impl is always set, implKind keeps the word
        var text =
            "{\n \"hooks\": [\n  { \"id\": \"wasm-guard\", \"event\": \"Stop\", \"impl\": \"wasm\" },\n  { \"id\": \"bare\", \"event\": \"Stop\" }\n ]\n}";
        var r = ByName("settings-hooks")
            .Parse(new ParseInput(Home + "/cafe-tools/hookhost/hooks.manifest.json", text, 1));
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["hook:Stop:wasm-guard"] =
                    "{\"event\":\"Stop\",\"impl\":\"command\",\"implKind\":\"wasm\",\"order\":1} @3",
                ["hook:Stop:bare"] = "{\"event\":\"Stop\",\"impl\":\"command\",\"order\":2} @4"
            },
            AttrsOf(r));
    }

    [Fact]
    public void Hooks_ScriptEntryOfAManifestHook_IsTheManifestsRow()
    {
        // a settings entry running a manifest hook's script by name is that hook; the next entry outside the manifest still
        // follows the manifest's hooks
        var text =
            "{ \"hooks\": { \"PreToolUse\": [ { \"hooks\": [\n { \"type\": \"command\", \"command\": \"node ~/cafe-tools/shared/hooks/kettle-guard.js\" },\n"
            + " { \"type\": \"command\", \"command\": \"node ~/cafe-tools/shared/steam.ps1\" }\n ] } ] } }";
        var r = ByName("settings-hooks").Parse(new ParseInput(Home + "/profile/settings.json", text, 1));
        Assert.Contains("file:~/profile/settings.json -runs-> hook:PreToolUse:kettle-guard @2", Edges(r));
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["hook:PreToolUse:steam"] =
                    "{\"event\":\"PreToolUse\",\"impl\":\"script\",\"implKind\":\"script\",\"order\":3,\"scope\":\"unknown\"} @3"
            },
            AttrsOf(r));
    }

    /// <summary>A manifest of two guards on PreToolUse (the second on line 4) and a Node hook on Stop, with a registry.</summary>
    private static string PipelineHome(string root)
    {
        var home = TextRefScan.NormalizePath(root)!;

        void Put(string relative, string text)
        {
            var to = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.WriteAllText(to, text);
        }

        Put("cafe-tools/hookhost/hooks.manifest.json",
            "{\n \"hooks\": [\n  { \"id\": \"first-guard\", \"event\": \"PreToolUse\", \"group\": 0, \"impl\": \"cs\" },\n"
            + "  { \"id\": \"trap-guard\", \"event\": \"PreToolUse\", \"group\": 1, \"impl\": \"cs\" },\n  { \"id\": \"wrap\", \"event\": \"Stop\", \"impl\": \"js\" }\n ],\n"
            + " \"groups\": { \"PreToolUse\": [ { \"matcher\": \"Bash\" }, { \"matcher\": \"Bash|PowerShell\" } ] }\n}\n");
        Put("profile/settings.json", "{ \"hooks\": { \"PreToolUse\": [ { \"matcher\": \"Bash\", \"hooks\": [\n"
                                     + "  { \"type\": \"command\", \"command\": \"brewhost\", \"args\": [\"run\", \"first-guard\"] },\n"
                                     + "  { \"type\": \"command\", \"command\": \"brewhost\", \"args\": [\"run\", \"trap-guard\"] } ] } ] } }\n");
        Put("cafe-tools/shared/hooks/rule-registry.js", JsRegistry.Replace("\r\n", "\n", StringComparison.Ordinal));
        return home;
    }

    [Fact]
    public void
        HookPipeline_OneSectionPerEvent_RowsInFiringOrderWithMatcherAndImplementation_TheEnforcingHookListsItsRules()
    {
        var root = Directory.CreateTempSubdirectory("aghub-pipeline-").FullName;
        try
        {
            var home = PipelineHome(root);
            var setup = Read(new HarnessSetup(OptionsFor(home)));
            var slots = PipelineSlots(setup, home);
            var registry = home + "/cafe-tools/shared/hooks/rule-registry.js";
            var rules = ByName("rules", setup).Parse(new ParseInput(registry, File.ReadAllText(registry), 1));
            var pipeline = AttrsOf(slots);

            string Key(string k)
            {
                return k.Replace(home, "~", StringComparison.Ordinal);
            }

            var rows = pipeline.ToDictionary(a => Key(a.Key), a => a.Value);
            Assert.Equal(["hook:PreToolUse:first-guard 1", "hook:PreToolUse:trap-guard 2", "hook:Stop:wrap 1"],
                rows.Select(a => $"{a.Key} {OrderOf(a.Value)}").Order(StringComparer.Ordinal));
            Assert.Contains("\"matcher\":\"Bash|PowerShell\"", rows["hook:PreToolUse:trap-guard"],
                StringComparison.Ordinal);
            Assert.EndsWith(" @4", rows["hook:PreToolUse:trap-guard"], StringComparison.Ordinal); // line 4 of the manifest
            Assert.Equal(["cs", "js"], rows.Values
                .Select(v => Regex.Match(v, "\"implKind\":\"(\\w+)\"").Groups[1].Value)
                .Distinct().Order(StringComparer.Ordinal));
            var enforcing = AttrsOf(rules);
            Assert.Equal( // counted and shadow rows are enforced by nothing
                new Dictionary<string, string>
                {
                    ["hook:PreToolUse:trap-guard"] =
                        "{\"effect\":\"gate\",\"rules\":[{\"effect\":\"gate\",\"id\":\"pipe-exit\",\"line\":7},"
                        + "{\"effect\":\"note\",\"id\":\"soft-note\",\"line\":15}]} @3"
                },
                enforcing);
            // expected: { events: 2, hooks: 3, enforcing: 1 }
            Assert.Equal(2,
                rows.Values.Select(v => Regex.Match(v, "\"event\":\"(\\w+)\"").Groups[1].Value).Distinct().Count());
            Assert.Equal(3, rows.Count);
            Assert.Single(enforcing);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    [Fact]
    public void Hooks_Effect_NoteOnly_IsANote()
    {
        // a hook whose enforced rows are all notes informs and never blocks: its effect is a note
        var root = Directory.CreateTempSubdirectory("aghub-note-").FullName;
        try
        {
            var home = PipelineHome(root);
            var setup = Read(new HarnessSetup(OptionsFor(home)));
            var registry = home + "/cafe-tools/shared/hooks/rule-registry.js";
            var notes =
                "//   trap-guard.js   DENIES the rows marked enforced\nconst R = [\n  {\n    id: 'n1',\n    enforced: true,\n    mainMode: 'note',\n  },\n"
                + "  {\n    id: 'n2',\n    enforced: true,\n    mainMode: 'note',\n  },\n];\n";
            var r = ByName("rules", setup).Parse(new ParseInput(registry, notes, 1));
            var attr = Assert.Single(r.Attrs!);
            Assert.Equal(
                "{\"effect\":\"note\",\"rules\":[{\"effect\":\"note\",\"id\":\"n1\",\"line\":4},{\"effect\":\"note\",\"id\":\"n2\",\"line\":9}]}",
                AttrJson.Canonical(attr.Json));
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    [Fact]
    public void ParseRegistry_ReadsIdStateSourceAndLineOfEveryRow_EnforcerOfNamesTheDenyingScript()
    {
        var root = Directory.CreateTempSubdirectory("aghub-registry-").FullName;
        try
        {
            var home = PipelineHome(root);
            var setup = Read(new HarnessSetup(OptionsFor(home)));
            var registry = home + "/cafe-tools/shared/hooks/rule-registry.js";
            var p = ByName("rules", setup);
            var r = p.Parse(new ParseInput(registry, File.ReadAllText(registry), 1));
            // the enforced rows (gate, note) with their lines, on the hook the header names; counted and shadow rows have no effect
            var attr = Assert.Single(r.Attrs!);
            Assert.Equal("hook:PreToolUse:trap-guard", Show(attr.Node).Replace(home, "~", StringComparison.Ordinal));
            Assert.Equal(
                "{\"effect\":\"gate\",\"rules\":[{\"effect\":\"gate\",\"id\":\"pipe-exit\",\"line\":7},{\"effect\":\"note\",\"id\":\"soft-note\",\"line\":15}]}",
                AttrJson.Canonical(attr.Json));
            // a registry whose rows are all counted or shadow enforces nothing: no attribute row
            var prose = "//   x.js   COUNTS them\nconst R = [\n  {\n    id: 'a',\n    enforced: false,\n  },\n];\n";
            Assert.Empty(p.Parse(new ParseInput(registry, prose, 1)).Attrs ?? []);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }
}
