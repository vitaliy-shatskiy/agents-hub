using AgentsHub.Atlas.Overlay;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Atlas.Tests;

/// <summary>The <c>atlas-refresh</c> job with the real parsers and Indexer over an invented tea shop built in a temp folder.</summary>
public sealed class AtlasRefreshJobTests : IAsyncLifetime
{
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "atlas-job-" + Guid.NewGuid().ToString("N"));
    private AtlasTestHost _h = null!;

    private string T => PathKeys.Canonical(_tmp)!;

    public async ValueTask InitializeAsync()
    {
        _h = await AtlasTestHost.CreateAsync();
        Write("home/profile/settings.json", """
                                            {
                                              "hooks": {
                                                "PreToolUse": [ { "matcher": "Bash", "hooks": [ { "type": "command", "command": "node ~/tools/shared/guard.js" } ] } ],
                                                "SessionStart": [ { "hooks": [ { "type": "command", "command": "tea hook session-start", "timeout": 2 } ] } ],
                                                "Stop": [ { "hooks": [ { "type": "command", "command": "tea hook brew" } ] } ]
                                              }
                                            }
                                            """);
        Write("home/tools/shared/guard.js", "const util = require('./lib/util.js');\nutil.check();\n");
        Write("home/tools/shared/lib/util.js", "module.exports = { check() {} };\n");
        Write("home/profile/skills/steep/SKILL.md",
            "---\nname: steep\ndescription: Steeps tea.\n---\nRun `guard.js` before pouring.\n");
        Write("home/.claude.json", """{ "mcpServers": { "kettle": { "command": "kettle-mcp" } } }""");
        Write("repo/Tea.slnx", """
                               <Solution>
                                 <Project Path="src/Tea.Cli/Tea.Cli.csproj" />
                                 <Project Path="src/Tea.Core/Tea.Core.csproj" />
                               </Solution>
                               """);
        Write("repo/src/Tea.Cli/Tea.Cli.csproj", """
                                                 <Project Sdk="Microsoft.NET.Sdk">
                                                   <PropertyGroup><AssemblyName>tea</AssemblyName></PropertyGroup>
                                                   <ItemGroup><ProjectReference Include="..\Tea.Core\Tea.Core.csproj" /></ItemGroup>
                                                 </Project>
                                                 """);
        Write("repo/src/Tea.Cli/Hooks/HookCommand.cs", """
                                                       namespace Tea.Cli.Hooks;

                                                       static class HookCommand
                                                       {
                                                           // D2: a hook never blocks the session
                                                           static async Task SessionStartAsync(HookRun run) => await Task.CompletedTask;
                                                       }
                                                       """);
        Write("repo/src/Tea.Core/Tea.Core.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
        Write("repo/src/Tea.Core/Pot.cs", "namespace Tea.Core;\n\n// D1, D2\npublic sealed class Pot;\n");
        Write("repo/docs/spec.md", "# Spec\n\n## Decisions\n\n1. One pot.\n2. Two cups.\n");
        Write("landscape/roles.json", """
                                      { "dirs": { "tests": "tests" }, "markers": { "hookRunType": "HookRun" }, "files": { "spec": "docs/spec.md" },
                                        "spec": { "heading": "Decisions", "citation": "D" } }
                                      """);
    }

    public async ValueTask DisposeAsync()
    {
        await _h.DisposeAsync();
        TempDirs.DeleteTree(_tmp);
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_tmp, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private AtlasSources Sources(string? extraAgents = null)
    {
        Write("landscape/landscape.config.local.json", $$"""
                                                         {
                                                           "sources": {
                                                             "hooks": { "settings": "~/profile/settings.json", "host": { "run": "run", "event": "event", "member": "--member", "exe": "teahost" } },
                                                             "skills": { "dirs": [ { "label": "user", "path": "~/profile/skills" } ] },
                                                             "agents": { "dirs": [ {{(extraAgents is null ? "" : $"{{ \"label\": \"user\", \"path\": \"{extraAgents}\" }}")}} ] },
                                                             "rules": { "registry": false },
                                                             "tools": { "root": "%TEA_TOOLS%" },
                                                             "mcp": { "claudeJson": "~/.claude.json" }
                                                           },
                                                           "project": { "root": "../repo", "roles": "roles.json" }
                                                         }
                                                         """);
        var map = LandscapeConfig.Read(Path.Combine(_tmp, "landscape", "landscape.config.local.json"), null,
            Path.Combine(_tmp, "home"),
            v => string.Equals(v, "TEA_TOOLS", StringComparison.Ordinal) ? Path.Combine(_tmp, "home", "tools") : null);
        Assert.Empty(map.Problems);
        return new AtlasSources(new AtlasOptions(map.Harness, map.Project, _h.Work,
            [.. map.Repos.Select(r => new IndexRoot(r, _h.Personal))]));
    }

    private Indexer IndexerOf(AtlasSources s, bool withSnapshots = true)
    {
        return new Indexer(_h.Graph, _h.Ubt, s.Parsers, [], [], withSnapshots ? s.Snapshots : null);
    }

    /// <summary>
    ///     A TOON row of <paramref name="cells" />: a key holding a colon (a drive letter, a hook) is quoted, as the
    ///     answer quotes it.
    /// </summary>
    private static string Row(params object?[] cells)
    {
        return string.Join(',', cells.Select(Toon.Scalar));
    }

    private static List<string> Rows(AtlasAnswer a)
    {
        return
        [
            .. a.Text.Split('\n').SkipWhile(l => !l.Contains("]{", StringComparison.Ordinal)).Skip(1)
                .TakeWhile(l => l.StartsWith("  ", StringComparison.Ordinal))
                .Select(l => l.Trim())
        ];
    }

    [Fact]
    public async Task RefreshJob_IndexesReposAndHarness_TheAtlasAnswers()
    {
        var sources = Sources();
        Assert.Equal([T + "/repo", T + "/home/tools", T + "/home/profile/skills"],
            [.. sources.Roots.Select(r => PathKeys.Canonical(r.Path))]);
        Assert.Equal([T + "/home/profile/settings.json", T + "/home/.claude.json"],
            [.. sources.Files!.Paths!.Select(p => PathKeys.Canonical(p))]);
        var job = new AtlasRefreshJob(IndexerOf(sources), sources);
        Assert.Equal("atlas-refresh", job.Kind);

        var outcome = await job.RunAsync(null, None);

        Assert.True(outcome.Ok, outcome.Detail);
        Assert.Matches(
            @"^\d+ files, \+\d+/-0 edges, 0 sources changed, 0 edges drifted, 0 errors, 0 catalog problems, \d+ notes$",
            outcome.Detail);
        // the harness is indexed as the work organisation's here: asked from one of its projects (no project sees the personal nodes only)
        await _h.Ubt.CreateProjectAsync(_h.Work, "TEA", "Tea", ChangeContext.Owner, None);
        var atlas = new AtlasService(_h.Graph, _h.Ubt);
        var runs = await atlas.AskAsync(
            new AtlasQuery(AtlasQuestion.Runs, T + "/home/profile/settings.json", Project: "TEA"), None);
        var settings = $"file:{T}/home/profile/settings.json";
        string start = $"SessionStart:tea#{Hash(runs, "SessionStart")}", stop = $"Stop:tea#{Hash(runs, "Stop")}";
        Assert.Equal(
        [
            Row(1, "hook", "PreToolUse:guard", "guard", settings, false),
            Row(1, "hook", start, "tea", settings, false),
            Row(1, "hook", stop, "tea", settings, false),
            Row(2, "script", $"{T}/home/tools/shared/guard.js", "guard.js", "hook:PreToolUse:guard", false),
            Row(2, "hook-verb", $"{T}/repo@tea hook brew", "tea hook brew", "hook:" + stop,
                true),
            Row(2, "hook-verb", $"{T}/repo@tea hook session-start", "tea hook session-start", "hook:" + start, false),
            Row(3, "script", $"{T}/home/tools/shared/lib/util.js", "util.js", $"script:{T}/home/tools/shared/guard.js",
                false)
        ], Rows(runs));
        var decisions = await atlas.AskAsync(new AtlasQuery(AtlasQuestion.Decisions, "Tea.Core.csproj", Project: "TEA"),
            None);
        Assert.Equal([Row("D1", 1, $"{T}/repo/src/Tea.Core/Pot.cs"), Row("D2", 1, $"{T}/repo/src/Tea.Core/Pot.cs")],
            Rows(decisions));
        var verb = await atlas.AskAsync(
            new AtlasQuery(AtlasQuestion.Decisions, "tea hook session-start", Project: "TEA"), None);
        Assert.Equal([Row("D2", 1, $"{T}/repo/src/Tea.Cli/Hooks/HookCommand.cs")], Rows(verb));
        var cli = await atlas.AskAsync(new AtlasQuery(AtlasQuestion.DependsOn, "Tea.Cli.csproj", Project: "TEA"), None);
        Assert.Equal(
            [Row("references", "solution-project", $"{T}/repo/src/Tea.Core/Tea.Core.csproj", "Tea.Core", false)],
            Rows(cli));
        var steep = await atlas.AskAsync(new AtlasQuery(AtlasQuestion.DependsOn, "skill:steep", Project: "TEA"), None);
        Assert.Equal([Row("names", "script", $"{T}/home/tools/shared/guard.js", "guard.js", false)], Rows(steep));
        var defined =
            await atlas.AskAsync(new AtlasQuery(AtlasQuestion.DependedOnBy, $"decision:{T}/repo@D2", Project: "TEA"),
                None);
        Assert.Equal([
            Row("cites", "file", $"{T}/repo/src/Tea.Cli/Hooks/HookCommand.cs",
                $"{T}/repo/src/Tea.Cli/Hooks/HookCommand.cs", false),
            Row("cites", "file", $"{T}/repo/src/Tea.Core/Pot.cs", $"{T}/repo/src/Tea.Core/Pot.cs", false)
        ], Rows(defined));

        var again = await job.RunAsync(null, None);
        Assert.True(again.Ok, again.Detail);
        Assert.StartsWith($"{outcome.Detail.Split(' ')[0]} files, +0/-0 edges", again.Detail, StringComparison.Ordinal);
    }

    private static string Hash(AtlasAnswer a, string ev)
    {
        var line = a.Text.Split('\n').Single(l =>
            l.Contains("1,hook,", StringComparison.Ordinal) && l.Contains($"{ev}:tea#", StringComparison.Ordinal));
        var at = line.IndexOf('#', StringComparison.Ordinal);
        return line.Substring(at + 1, 8);
    }

    [Fact]
    public void EveryKindTheAtlasParsersEmit_IsOneAPushTakes()
    {
        // a kind a parser starts to write must be in AtlasIngest's kind lists, or this fails
        Write("home/profile/agents/brewer.md",
            "---\nname: brewer\ndescription: Brews tea.\ntools: Read, Bash\nmodel: opus\n---\nUse the steep skill.\n");
        var snapshot = AtlasSnapshot.Build(Sources("~/profile/agents"), None);

        var nodes = snapshot.Slots
            .SelectMany(s => s.Nodes.Select(n => n.Ref).Concat(s.Edges.SelectMany(e => new[] { e.From, e.To })))
            .Select(r => r.Kind).ToHashSet(StringComparer.Ordinal);
        var edges = snapshot.Slots.SelectMany(s => s.Edges).Select(e => e.Kind).ToHashSet(StringComparer.Ordinal);

        Assert.Empty(nodes.Except(AtlasIngest.NodeKinds, StringComparer.Ordinal));
        Assert.Empty(edges.Except(AtlasIngest.EdgeKinds, StringComparer.Ordinal));
        Assert.True(nodes.Count >= 10,
            string.Join(",", nodes.Order(StringComparer.Ordinal)));
        Assert.Equal(AtlasIngest.EdgeKinds.Order(StringComparer.Ordinal), edges.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task RefreshJob_MissingRoot_ReportedAndFails()
    {
        var sources = Sources("~/profile/agents");
        var outcome = await new AtlasRefreshJob(IndexerOf(sources), sources).RunAsync(null, None);
        Assert.False(outcome.Ok);
        Assert.Contains("0 errors, 1 catalog problems", outcome.Detail,
            StringComparison.Ordinal);
        Assert.Contains($"harness catalog: {Path.Combine(_tmp, "home", "profile", "agents")}: agent root missing",
            outcome.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshJob_IndexerWithoutTheSnapshots_Fails()
    {
        var sources = Sources();
        var outcome = await new AtlasRefreshJob(IndexerOf(sources, false), sources).RunAsync(null, None);
        Assert.False(outcome.Ok);
        Assert.Contains("harness catalog: never taken: the hub's Indexer was built without AtlasSources.Snapshots",
            outcome.Detail, StringComparison.Ordinal);
        Assert.Contains("; and ", outcome.Detail,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[{\"path\": \"x\", \"orgId\": 1}]")]
    [InlineData("{\"roots\": []}")]
    public async Task RefreshJob_Arguments_Refused(string args)
    {
        var sources = Sources();
        var outcome = await new AtlasRefreshJob(IndexerOf(sources), sources).RunAsync(args, None);
        Assert.False(outcome.Ok);
        Assert.StartsWith("bad arguments", outcome.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Sources_NestedTrees_EachFileReadOnce_FilesInsideATreeNotBatched()
    {
        var home = Path.Combine(_tmp, "nest");
        var harness = new HarnessOptions(home, Path.Combine(home, "tools"),
            SkillRoots: [Path.Combine(home, "tools", "skills"), Path.Combine(home, "tools")],
            SettingsFiles: [Path.Combine(home, "tools", "settings.json"), Path.Combine(home, "settings.json")],
            ProjectRoots: [Path.Combine(home, "ignored")]);
        var sources = new AtlasSources(new AtlasOptions(harness, new ProjectOptions([Path.Combine(home, "ignored")]), 2,
            [new IndexRoot(Path.Combine(home, "tools", "repo"), 1)]));
        var n = PathKeys.Canonical(home);
        Assert.Equal([(n + "/tools/repo", 1L, ""), (n + "/tools", 2L, "repo,skills"), (n + "/tools/skills", 2L, "")],
            [.. sources.Roots.Select(r => (PathKeys.Canonical(r.Path), r.OrgId, string.Join(',', r.Exclude ?? [])))]);
        Assert.Equal([Path.Combine(home, "settings.json")],
            sources.Files!.Paths);
        Assert.Equal([Path.Combine(home, "tools", "repo")],
            sources.Project.Options.Repos);
        Assert.Equal([Path.Combine(home, "tools", "repo")], sources.Harness.Options.ProjectRoots);
        Assert.Equal(22,
            sources.Parsers
                .Count);
        Assert.Equal(sources.Parsers.Count, sources.Parsers.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal([sources.Harness.Name, sources.Project.Name], [.. sources.Snapshots.Select(s => s.Name)]);
    }

    [Fact]
    public async Task Refresh_WritesTheCommitOverlay_OnTheProjectTheRunWrote_ASecondRunKeepsIt()
    {
        var sources = Sources();
        var repo = Path.Combine(_tmp, "repo");
        var history = new FakeCommitHistory
        {
            Repos =
            {
                [repo] = new Dictionary<string, DateTimeOffset[]>(StringComparer.Ordinal)
                {
                    ["src/Tea.Core/Pot.cs"] = [DateTimeOffset.UtcNow.AddDays(-1)],
                    ["docs/spec.md"] = [DateTimeOffset.UtcNow.AddDays(-2)]
                }
            }
        };
        var commits = new CommitCounts(history, [new IndexRoot(repo, _h.Personal)]);
        var job = new AtlasRefreshJob(IndexerOf(sources), sources, _h.Generations, commits, _h.Graph);

        async Task<List<string>> RowsAsync()
        {
            return
            [
                .. (await _h.Graph.ParsedSetAsync([CommitCounts.Origin], null, [_h.Personal],
                    AtlasViews.NodeCap, 1, None)).Nodes
                .Where(n => n.Attrs.Count > 0)
                .Select(n => $"{n.Node.Ref.Kind} {n.Node.Ref.Key[(n.Node.Ref.Key.LastIndexOf('/') + 1)..]}")
                .Order(StringComparer.Ordinal)
            ];
        }

        var first = await job.RunAsync(null, None);
        var rows = await RowsAsync();
        var second = await job.RunAsync(null, None);

        Assert.Contains("; commit overlay: 2 files", first.Detail, StringComparison.Ordinal);
        Assert.Equal(["file Pot.cs", "file spec.md", "solution-project Tea.Core.csproj"], rows);
        Assert.Contains("; commit overlay: 2 files", second.Detail, StringComparison.Ordinal);
        Assert.Equal(rows, await RowsAsync());
    }
}