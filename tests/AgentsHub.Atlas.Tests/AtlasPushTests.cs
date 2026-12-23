using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Atlas.Tests;

public sealed class AtlasPushTests : IAsyncLifetime
{
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "atlas-push-" + Guid.NewGuid().ToString("N"));
    private AtlasTestHost _h = null!;

    public async ValueTask InitializeAsync()
    {
        _h = await AtlasTestHost.CreateAsync();
        Settings(true);
        Write("home/tools/shared/guard.js", "module.exports = {};\n");
        Write("home/tools/shared/stopper.js", "const util = require('./lib/util.js');\nutil.stop();\n");
        Write("home/tools/shared/lib/util.js", "module.exports = { stop() {} };\n");
        Write("repo/Tea.slnx",
            "<Solution>\n  <Project Path=\"src/Tea.Cli/Tea.Cli.csproj\" />\n  <Project Path=\"src/Tea.Core/Tea.Core.csproj\" />\n</Solution>\n");
        Write("repo/src/Tea.Cli/Tea.Cli.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup><ProjectReference Include=\"..\\Tea.Core\\Tea.Core.csproj\" /></ItemGroup>\n</Project>\n");
        Write("repo/src/Tea.Core/Tea.Core.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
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

    private void Settings(bool withStop)
    {
        Write("home/profile/settings.json", $$"""
                                              {
                                                "hooks": {
                                                  "PreToolUse": [ { "matcher": "Bash", "hooks": [ { "type": "command", "command": "node ~/tools/shared/guard.js" } ] } ]{{(withStop ? """
                                                      ,
                                                      "Stop": [ { "hooks": [ { "type": "command", "command": "node ~/tools/shared/stopper.js" } ] } ]
                                                      """ : "")}}
                                                }
                                              }
                                              """);
    }

    private AtlasSources Sources(AtlasTestHost h, bool settings = true, bool skills = false)
    {
        Write("landscape/landscape.config.local.json", $$"""
                                                         {
                                                           "sources": {
                                                             "hooks": { "settings": {{(settings ? "\"~/profile/settings.json\"" : "false")}} },
                                                             "tools": { "root": "~/tools" },
                                                             "skills": { "dirs": [ {{(skills ? "{ \"label\": \"user\", \"path\": \"~/profile/skills\" }" : "")}} ] },
                                                             "rules": { "registry": false },
                                                             "mcp": { "claudeJson": false }
                                                           },
                                                           "project": { "root": "../repo", "roles": false }
                                                         }
                                                         """);
        var map = LandscapeConfig.Read(Path.Combine(_tmp, "landscape", "landscape.config.local.json"), null,
            Path.Combine(_tmp, "home"), _ => null);
        Assert.Empty(map.Problems);
        return new AtlasSources(new AtlasOptions(map.Harness, map.Project, h.Personal,
            [.. map.Repos.Select(r => new IndexRoot(r, h.Personal))]));
    }

    private static async Task<string> AskAsync(AtlasTestHost h, AtlasQuestion question, string subject)
    {
        return (await new AtlasService(h.Graph, h.Ubt).AskAsync(new AtlasQuery(question, subject), None)).Text;
    }

    [Fact]
    public async Task Push_WritesWhatTheRefreshJobWrites_TheAtlasAnswers()
    {
        await using var job = await AtlasTestHost.CreateAsync();
        var jobSources = Sources(job);
        var outcome =
            await new AtlasRefreshJob(new Indexer(job.Graph, job.Ubt, jobSources.Parsers, [], [], jobSources.Snapshots),
                jobSources).RunAsync(null, None);
        Assert.True(outcome.Ok, outcome.Detail);

        var snapshot = AtlasSnapshot.Build(Sources(_h), None);
        var result = await AtlasIngest.IngestAsync(_h.Graph, snapshot, ChangeContext.Owner, None);

        Assert.Empty(snapshot.Problems);
        Assert.Empty(snapshot.Errors);
        Assert.Empty(result.Errors);
        Assert.True(result.Added > 0, $"{result}");
        var settings = Path.Combine(_tmp, "home", "profile", "settings.json");
        foreach (var (question, subject) in new[]
                 {
                     (AtlasQuestion.Runs, settings), (AtlasQuestion.Runs, "hook:Stop:stopper"),
                     (AtlasQuestion.DependsOn, "Tea.Cli.csproj")
                 })
            Assert.Equal(await AskAsync(job, question, subject), await AskAsync(_h, question, subject));
        Assert.Contains("stopper.js", await AskAsync(_h, AtlasQuestion.Runs, "hook:Stop:stopper"),
            StringComparison.Ordinal);
        Assert.All(snapshot.Slots, s => Assert.Contains(s.Origin, AtlasIngest.Origins));
    }

    [Fact]
    public async Task RePush_IsIdempotent_ARemovedHookAndADeletedFileLoseTheirEdges()
    {
        var first = await AtlasIngest.IngestAsync(_h.Graph, AtlasSnapshot.Build(Sources(_h), None), ChangeContext.Owner,
            None);
        var again = await AtlasIngest.IngestAsync(_h.Graph, AtlasSnapshot.Build(Sources(_h), None), ChangeContext.Owner,
            None);
        Assert.True(first.Added > 0);
        Assert.Equal((0, 0, 0), (again.Added, again.Removed, again.Dropped));

        var tools = PathKeys.Canonical(Path.Combine(_tmp, "home", "tools"))!;
        var stopper = PathKeys.Canonical(Path.Combine(_tmp, "home", "tools", "shared", "stopper.js"))!;
        Assert.Contains(await _h.Graph.ParsedSourcesAsync(tools, None),
            s => s.SourcePath == stopper);
        Settings(false);
        File.Delete(Path.Combine(_tmp, "home", "tools", "shared", "stopper.js"));
        var after = await AtlasIngest.IngestAsync(_h.Graph, AtlasSnapshot.Build(Sources(_h), None), ChangeContext.Owner,
            None);

        Assert.Empty(after.Errors);
        Assert.True(after.Removed > 0, $"{after}");
        Assert.True(after.Dropped >= 1,
            $"{after}");
        Assert.DoesNotContain(await _h.Graph.ParsedSourcesAsync(tools, None), s => s.SourcePath == stopper);
        // the graph keeps nodes (no node is ever deleted); the hook runs nothing any more
        Assert.Contains("runs[0]", await AskAsync(_h, AtlasQuestion.Runs, "hook:Stop:stopper"),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Push_LeavesAnotherWritersSlotUnderAPushedTree()
    {
        // the hub's own text-reference parsers write under the same trees (a fact citing a script): the push's catch-up never drops them
        var gone = PathKeys.Canonical(Path.Combine(_tmp, "home", "tools", "shared", "notes.md"))!;
        await _h.Graph.ReplaceEdgesAsync(_h.Personal, "parser:path", gone,
            [new EdgeDraft(new NodeRef("file", gone), "cites", new NodeRef("file", gone + ".x"))],
            ChangeContext.Hub, None);

        var result = await AtlasIngest.IngestAsync(_h.Graph, AtlasSnapshot.Build(Sources(_h), None),
            ChangeContext.Owner, None);

        Assert.Equal(0, result.Dropped);
        Assert.Contains(
            await _h.Graph.ParsedSourcesAsync(PathKeys.Canonical(Path.Combine(_tmp, "home", "tools"))!, None),
            s => s.Origin == "parser:path" && s.SourcePath == gone);
    }

    [Fact]
    public async Task Ingest_ANodeOrAnEdgeOfAKindNoAtlasParserWrites_RefusesTheWholePush_NothingWritten()
    {
        var hook = new NodeRef("hook", "Stop:x");
        var script = new NodeRef("script", "/t/x.js");
        var good = new AtlasSlot(_h.Personal, "parser:settings-hooks", "/t/settings.json",
            [new EdgeDraft(hook, "runs", script)], []);
        var cases = new[]
        {
            new AtlasSlot(_h.Personal, "parser:skills", "/t/SKILL.md", [],
                [new NodeDraft(new NodeRef("fact", "F-1"), "the fact's text")]),
            new AtlasSlot(_h.Personal, "parser:skills", "/t/SKILL.md",
                [new EdgeDraft(hook, "runs", new NodeRef("task", "DM-1"))], []),
            new AtlasSlot(_h.Personal, "parser:skills", "/t/SKILL.md", [new EdgeDraft(hook, "holds", script)], [])
        };
        foreach (var bad in cases)
        {
            var ex = await Assert.ThrowsAsync<RefusedException>(() =>
                AtlasIngest.IngestAsync(_h.Graph, new AtlasSnapshot([], [good, bad], 0, [], [], []),
                    ChangeContext.Owner, None));
            Assert.Contains("nothing was written", ex.Message, StringComparison.Ordinal);
        }

        Assert.Empty(await _h.Graph.ParsedSourcesOfAsync([.. AtlasIngest.Origins], None));
        Assert.Null(await _h.Graph.NodeAsync(new NodeRef("fact", "F-1"), None));
    }

    [Fact]
    public async Task Ingest_AWorkSlotsNodeDraft_NeverNamesAPersonalNode()
    {
        var hook = new NodeRef("hook", "Stop:x");
        var other = new NodeRef("hook", "Stop:w");
        var script = new NodeRef("script", "/t/x.js");
        var mine = new AtlasSlot(_h.Personal, "parser:settings-hooks", "/t/settings.json",
            [new EdgeDraft(hook, "runs", script)], [new NodeDraft(hook, "mine")]);
        var theirs = new AtlasSlot(_h.Work, "parser:settings-hooks", "/w/settings.json",
            [new EdgeDraft(hook, "runs", script), new EdgeDraft(other, "runs", script)],
            [new NodeDraft(hook, "work name", true), new NodeDraft(other, "work name", true)]);

        var result = await AtlasIngest.IngestAsync(_h.Graph, new AtlasSnapshot([], [mine, theirs], 0, [], [], []),
            ChangeContext.Owner, None);

        Assert.Empty(result.Errors);
        var node = (await _h.Graph.NodeAsync(hook, None))!;
        Assert.Equal((_h.Personal, "mine", false), (node.OrgId, node.Label, node.IsUnresolved));
        Assert.Equal("work name",
            (await _h.Graph.NodeAsync(other, None))!.Label);
    }

    [Fact]
    public async Task HubIndexer_RunningTheAtlasParsers_DropsItsOwnDeletedFile_TheKeptOriginsNotWithStanding()
    {
        // a hub with Atlas:LandscapeConfig: its Indexer runs the Atlas's parsers, so they are its own and a deleted file loses its edges
        var sources = Sources(_h);
        var indexer = new Indexer(_h.Graph, _h.Ubt, sources.Parsers, [], [], sources.Snapshots,
            new IndexerOptions(KeptOrigins: AtlasIngest.Origins));
        Assert.True((await new AtlasRefreshJob(indexer, sources).RunAsync(null, None)).Ok);
        var tools = PathKeys.Canonical(Path.Combine(_tmp, "home", "tools"))!;
        var stopper = PathKeys.Canonical(Path.Combine(_tmp, "home", "tools", "shared", "stopper.js"))!;
        Assert.Contains(await _h.Graph.ParsedSourcesAsync(tools, None), s => s.SourcePath == stopper);

        File.Delete(Path.Combine(_tmp, "home", "tools", "shared", "stopper.js"));
        await new AtlasRefreshJob(indexer, sources).RunAsync(null, None);

        Assert.DoesNotContain(await _h.Graph.ParsedSourcesAsync(tools, None), s => s.SourcePath == stopper);
    }

    [Fact]
    public async Task Push_IsTheWholeAtlas_AFileTakenOutOfTheConfigAndClaudeJsonLoseTheirEdges_AMissingTreeKeepsItsOwn()
    {
        var claudeJson = PathKeys.Canonical(Path.Combine(_tmp, "home", ".claude.json"))!;
        await _h.Graph.ReplaceEdgesAsync(_h.Personal, "parser:mcp-config", claudeJson,
            [new EdgeDraft(new NodeRef("file", claudeJson), "references", new NodeRef("mcp-server", "kettle"))],
            ChangeContext.Hub, None);
        var skill = PathKeys.Canonical(Path.Combine(_tmp, "home", "profile", "skills", "steep", "SKILL.md"))!;
        await _h.Graph.ReplaceEdgesAsync(_h.Personal, "parser:skills", skill,
            [new EdgeDraft(new NodeRef("skill", "steep"), "implements", new NodeRef("file", skill))], ChangeContext.Hub,
            None);
        var settings = PathKeys.Canonical(Path.Combine(_tmp, "home", "profile", "settings.json"))!;

        var first = await AtlasIngest.IngestAsync(_h.Graph, AtlasSnapshot.Build(Sources(_h, skills: true), None),
            ChangeContext.Owner, None);

        var after = await _h.Graph.ParsedSourcesOfAsync([.. AtlasIngest.Origins], None);
        Assert.Equal(1, first.Dropped);
        Assert.DoesNotContain(after, s => s.SourcePath == claudeJson);
        Assert.Contains(after,
            s => s.SourcePath == skill);
        Assert.Contains(after, s => s.SourcePath == settings);

        var second = await AtlasIngest.IngestAsync(_h.Graph, AtlasSnapshot.Build(Sources(_h, false), None),
            ChangeContext.Owner, None);

        after = await _h.Graph.ParsedSourcesOfAsync([.. AtlasIngest.Origins], None);
        Assert.True(second.Dropped >= 2,
            $"{second}");
        Assert.DoesNotContain(after, s => s.SourcePath == settings);
        Assert.DoesNotContain(after, s => s.SourcePath == skill);
    }

    [Fact]
    public async Task Push_DroppingMoreThanHalf_RefusedWithoutTheFlag_NothingWritten_WrittenWithIt()
    {
        await AtlasIngest.IngestAsync(_h.Graph, AtlasSnapshot.Build(Sources(_h), None), ChangeContext.Owner, None);
        var live = await AtlasIngest.LiveEdgesAsync(_h.Graph, None);
        Assert.True(live > 0);
        var empty = new AtlasSnapshot([], [], 0, [], [], [], null, _h.Personal);

        var ex = await Assert.ThrowsAsync<RefusedException>(() =>
            AtlasIngest.IngestAsync(_h.Graph, empty, ChangeContext.Owner, None));

        Assert.Contains($"would drop {live} of the hub's {live} Atlas edges", ex.Message, StringComparison.Ordinal);
        Assert.Equal(live, await AtlasIngest.LiveEdgesAsync(_h.Graph, None));
        var allowed = await AtlasIngest.IngestAsync(_h.Graph, empty, ChangeContext.Owner, None, true);
        Assert.Equal(live, allowed.Removed);
        Assert.Equal(0, await AtlasIngest.LiveEdgesAsync(_h.Graph, None));
    }

    [Fact]
    public async Task Ingest_RefusesAnOriginNoAtlasParserWrites()
    {
        var snapshot = new AtlasSnapshot([], [new AtlasSlot(_h.Personal, "parser:fact-path", "/x/card.md", [], [])], 0,
            [], [], []);

        var ex = await Assert.ThrowsAsync<RefusedException>(() =>
            AtlasIngest.IngestAsync(_h.Graph, snapshot, ChangeContext.Owner, None));

        Assert.Contains("parser:fact-path", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_AFileTheParsersFailOn_IsKept_NotDropped()
    {
        Write("home/profile/settings.json", "{ not json");

        var snapshot = AtlasSnapshot.Build(Sources(_h), None);

        var settings = PathKeys.Canonical(Path.Combine(_tmp, "home", "profile", "settings.json"))!;
        var slots = snapshot.Slots.Where(s => s.SourcePath == settings).ToList();
        Assert.NotEmpty(slots);
        Assert.All(slots, s => Assert.True(s.Keep || s.Edges.Count == 0));
    }
}