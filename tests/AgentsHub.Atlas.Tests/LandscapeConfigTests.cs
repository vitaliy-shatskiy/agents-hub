using System.Text.Json;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Atlas.Tests;

public sealed class LandscapeConfigTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "atlas-config-" + Guid.NewGuid().ToString("N"));

    public LandscapeConfigTests()
    {
        Directory.CreateDirectory(_tmp);
    }

    public void Dispose()
    {
        TempDirs.DeleteTree(_tmp);
    }

    private string In(params string[] parts)
    {
        return Path.GetFullPath(Path.Combine([_tmp, .. parts]));
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_tmp, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void ExampleConfigAndRoles_MapToTheOptions()
    {
        var repo = Path.Combine(RepoRoot.Find(), "tests", "AgentsHub.Atlas.Tests", "Fixtures", "cafe-repo");
        var landscape = Path.Combine(repo, "tools", "landscape");
        var home = In("home");

        var map = LandscapeConfig.Read(Path.Combine(landscape, "landscape.config.example.json"), null, home,
            v => string.Equals(v, "USERPROFILE", StringComparison.Ordinal) ? home : null);

        var h = map.Harness;
        Assert.Equal(home, h.Home);
        Assert.Equal([In("home", ".barista", "settings.json")], h.SettingsFiles);
        Assert.Equal([In("home", ".barista-tools", "common", "pourhost", "hooks.manifest.json")], h.HookManifests);
        Assert.Equal(new HookHostShape("brew", "pour", "--cup", "pourhost"), h.Host! with { Wrappers = null });
        Assert.Equal(["grind-timer"], h.Host.Wrappers);
        Assert.Equal((In("home", ".barista-tools"), "common"), (h.ToolsRoot, h.SharedTier));
        Assert.Equal([In("home", ".barista", "skills"), In("home", ".barista-night", "skills")], h.SkillRoots);
        Assert.Equal([In("home", ".barista", "agents")], h.AgentRoots);
        Assert.Equal([], h.AgentKindWords!);
        Assert.Equal([In("home", ".barista", "rules")], h.RuleRoots);
        Assert.Equal(In("home", ".barista-tools", "common", "hooks", "recipe-registry.js"), h.RuleRegistry);
        Assert.Equal([In("home", ".barista.json")], h.McpConfigFiles);
        Assert.Empty(h.Plugins!);
        Assert.Empty(h.ScriptRoots!);
        Assert.Null(h.ProjectRoots);

        var p = map.Project;
        Assert.Equal(["checks"], p.TestsDirs);
        Assert.Equal(("BrewLog", "log_Order", "PourRun"), (p.LogEntityAttribute, p.ChangeLogTable, p.HookRunType));
        Assert.Equal(("R", "docs/menu.md", "Recipes"), (p.DecisionLetter, p.SpecFile, p.DecisionHeading));
        Assert.Equal(["Retired"], p.DecisionSuperseded);
        Assert.Equal(["Adjusted"], p.DecisionAmended);
        Assert.Equal(("deploy/open-cafe.ps1", "Cafe__PipeName"), (p.InstallScript, p.PipeSetting));
        Assert.Equal(["PantryRestocker"], p.Stores!.Single(s => string.Equals(s.Id, "pantry", StringComparison.Ordinal)).FileUsers);
        Assert.Null(p.Stores!.Single(s => string.Equals(s.Id, "till", StringComparison.Ordinal)).FileUsers);
        Assert.Equal([new DeclaredAccess("OrderWriter", "write"), new DeclaredAccess("OrderReader", "read")], p.Access);
        Assert.Equal(Path.Combine(landscape, "planned", "cafe-hub.json"), p.PlannedFile);
        Assert.Null(p.Repos);

        Assert.Equal(Path.GetFullPath(repo), p.Root);
        Assert.Equal([Path.GetFullPath(repo)], map.Repos);
        Assert.Equal([$"{In("home", ".barista", "plugins", "installed_plugins.json")}: missing"], map.Problems);
    }

    [Fact]
    public void Plugins_FalseFlags_AndAProjectOfNone()
    {
        Write("plugins/latte/skills/froth/SKILL.md", "---\nname: froth\n---\n");
        Write("plugins/latte/.mcp.json", "{}");
        Write("plugins/mocha/agents/x.md", "x");
        Write("home/installed_plugins.json", $$"""
                                               { "version": 2, "plugins": {
                                                   "latte@cafe-market": [ { "installPath": {{JsonSerializer.Serialize(In("plugins", "latte"))}}, "version": "1.0.0" } ],
                                                   "mocha@cafe-market": [ { "installPath": "..\\plugins\\mocha" } ],
                                                   "broken@cafe-market": [ { "version": "0.1.0" } ] } }
                                               """);
        Write("cfg/landscape.config.local.json", """
                                                 {
                                                   // a comment, as JSON5 readers allow; and a trailing comma
                                                   "sources": {
                                                     "plugins": { "installedFile": "~/installed_plugins.json" },
                                                     "skills": { "dirs": [ { "label": "user", "path": "skills" } ] },
                                                     "agents": { "dirs": [], "plugins": false, "kindWords": ["cell"] },
                                                     "rules": { "dirs": [ { "label": "user", "path": "%RULES%" } ], "registry": false },
                                                     "tools": { "root": "~/tools", "sharedTier": "common" },
                                                     "mcp": { "claudeJson": false, "plugins": true },
                                                   },
                                                   "project": false
                                                 }
                                                 """);
        var map = LandscapeConfig.Read(In("cfg", "landscape.config.local.json"), null, In("home"),
            v => string.Equals(v, "RULES", StringComparison.Ordinal) ? "~/rules" : null);

        var h = map.Harness;
        Assert.Equal(
            [new HarnessPlugin("latte", In("plugins", "latte")), new HarnessPlugin("mocha", In("plugins", "mocha"))],
            h.Plugins);
        Assert.Equal([In("cfg", "skills"), In("plugins", "latte", "skills")],
            h.SkillRoots);
        Assert.Empty(h.AgentRoots!);
        Assert.Equal(["cell"], h.AgentKindWords);
        Assert.Equal([In("home", "rules")], h.RuleRoots);
        Assert.Null(h.RuleRegistry);
        Assert.Null(h.McpConfigFiles);
        Assert.Null(h.SettingsFiles);
        Assert.Null(h.Host);
        Assert.Equal((In("home", "tools"), "common"), (h.ToolsRoot, h.SharedTier));
        Assert.Empty(map.Repos);
        Assert.Equal(new ProjectOptions(), map.Project);
        Assert.Equal(
            [
                $"{In("home", "installed_plugins.json")}: plugin broken@cafe-market has no installPath: its servers, skills and agents are not read"
            ],
            map.Problems);
    }

    [Fact]
    public void NoToolsRoot_NoSharedTier_MissingRolesSaid()
    {
        Write("cfg/landscape.config.local.json",
            """{ "sources": { "hooks": { "manifest": "m.json" } }, "core": { "settings": "~/s.json" } }""");
        Write("off/landscape.config.local.json", """
                                                 { "sources": { "hooks": { "settings": false }, "tools": { "root": "~/t", "sharedTier": false } }, "core": { "settings": "~/s.json" } }
                                                 """);
        var off = LandscapeConfig.Read(In("off", "landscape.config.local.json"), null, In("home"), _ => null);
        Assert.Null(off.Harness.SettingsFiles);
        Assert.Equal((In("home", "t"), null),
            (off.Harness.ToolsRoot, off.Harness.SharedTier));
        var map = LandscapeConfig.Read(In("cfg", "landscape.config.local.json"), null, In("home"), _ => null);
        Assert.Null(map.Harness.ToolsRoot);
        Assert.Null(map.Harness.SharedTier);
        Assert.Equal([In("home", "s.json")], map.Harness.SettingsFiles);
        Assert.Equal([In("cfg", "m.json")], map.Harness.HookManifests);
        Assert.Equal([$"{In("cfg", "planned", "roles.json")}: missing"], map.Problems);
        Assert.Equal([Path.GetFullPath(Path.Combine(_tmp, "cfg", "..", ".."))], map.Repos);
    }

    [Fact]
    public void Config_MissingOrNoObject_Throws()
    {
        Assert.Throws<FormatException>(() => LandscapeConfig.Read(In("none.json"), null, In("home"), _ => null));
        Write("list.json", "[1]");
        Assert.Throws<FormatException>(() => LandscapeConfig.Read(In("list.json"), null, In("home"), _ => null));
    }

    [Theory]
    [InlineData("%X%/a", "x-value/a")]
    [InlineData("%NOPE%/a", "cfg/%NOPE%/a")]
    [InlineData("~", "home")]
    [InlineData("~/a/b", "home/a/b")]
    [InlineData("~\\a", "home/a")]
    [InlineData("rel/a", "cfg/rel/a")]
    [InlineData("../up", "up")]
    public void ExpandPath_VariableHomeOrRelative_FullPath(string path, string expected)
    {
        var got = LandscapeConfig.ExpandPath(path, In("cfg"), In("home"), v => string.Equals(v, "X", StringComparison.Ordinal) ? In("x-value") : null);
        Assert.Equal(Path.GetFullPath(Path.Combine(_tmp, expected)), got);
    }
}