using System.Globalization;
using System.Text.Json;
using AgentsHub.Cli.Verbs;
using Google.Protobuf;

namespace AgentsHub.Cli.Tests;

public sealed class AtlasViewVerbTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aghub-atlas-view-" + Guid.NewGuid().ToString("N"));

    public AtlasViewVerbTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    private string EchoBundle()
    {
        var path = Path.Combine(_dir, "echo.mjs");
        File.WriteAllText(path, """
                                const chunks = [];
                                for await (const c of process.stdin) chunks.push(c);
                                const i = JSON.parse(Buffer.concat(chunks).toString("utf8"));
                                process.stdout.write(JSON.stringify({ path: i.path, search: i.search, scope: i.scope, limit: i.limit, command: i.command, generation: i.generation, set: i.set }));
                                """);
        return path;
    }

    private static AtlasViewReply Reply()
    {
        return new AtlasViewReply
        {
            View = "landscape", Scope = "project DM", EdgesTotal = 1, ReadAtUnixMs = 1,
            Generation = new AtlasGenerationInfo { Id = 41, AtUnixMs = 1_760_000_000_000, By = "push", Counted = true },
            Nodes =
            {
                new AtlasViewNode
                {
                    Ref = "skill:brew", Kind = "skill", Key = "brew", Label = "brew",
                    Attrs =
                    {
                        new AtlasViewAttr
                            { Origin = "parser:skills", SourcePath = "s.md", Line = 3, Json = "{\"a\":1}" }
                    },
                    SourcePath = "s.md", Line = 3, ProjectKeys = { "DM" }
                },
                new AtlasViewNode
                {
                    Ref = "file:run.ps1", Kind = "file", Key = "run.ps1", Label = "run.ps1", Work = true,
                    SourceChangedPath = "s.md", SourceChangedAtUnixMs = 1_760_000_000_500
                }
            },
            Edges =
            {
                new AtlasViewEdge
                {
                    Id = "QXRsYXNFZGdlOjE=", From = "skill:brew", To = "file:run.ps1", Kind = "references",
                    Origin = "parser:skills", SourcePath = "s.md", Line = 7
                }
            }
        };
    }

    private static FakeHub Hub(string? bundle, string? node = null)
    {
        var hub = new FakeHub { Replies = { ["AtlasView"] = _ => Reply() } };
        hub.Env[AtlasViewVerbs.BundleEnv] = bundle;
        hub.Env[AtlasViewVerbs.NodeEnv] = node;
        return hub;
    }

    [Fact]
    public async Task Views_PrintsTheHome_ToonAndJson()
    {
        var reply = new AtlasHomeReply
        {
            Scope = "all projects", ReadAtUnixMs = 1,
            Generation = new AtlasGenerationInfo
            { Id = 41, AtUnixMs = 1_760_000_000_000, By = "push", Slots = 3, Added = 2, Counted = true },
            Views =
            {
                new AtlasHomeCard
                {
                    View = "landscape",
                    Units =
                    {
                        new AtlasHomeUnit { Unit = "nodes", Count = 2000 },
                        new AtlasHomeUnit { Unit = "edges", Count = 5 }
                    },
                    Capped = true, GeneratedAtUnixMs = 1_760_000_000_000, Stale = "age"
                },
                new AtlasHomeCard
                    { View = "project", Units = { new AtlasHomeUnit { Unit = "repositories", Count = 0 } } }
            }
        };
        var hub = new FakeHub { Replies = { ["AtlasHome"] = _ => reply } };

        var (exit, output, error) = await hub.RunAsync("atlas", "views", "--project", "DM");
        var json = await hub.RunAsync("atlas", "views", "--json");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal("scope: all projects\ngeneration: \"41 at 2025-10-09T08:53:20Z by push\"\n"
                     + "changes: \"3 slots, 2 added, 0 removed, 0 dropped, 0 attribute rows changed, 0 problems\"\n"
                     + "views[2]{view,counts,capped,generatedAt,stale}:\n  landscape,2000+ nodes · 5 edges,true,\"2025-10-09T08:53:20Z\",age\n  project,0 repositories,false,null,null\n"
                     + "next: aghub atlas view <view> --project DM (views: landscape, project, dynamic, deployment, data-model, matrix, decisions, hooks)\n",
            output);
        Assert.Equal(reply, JsonParser.Default.Parse<AtlasHomeReply>(json.Out));
        var sent = (AtlasHomeRequest)hub.Calls[0].Request;
        Assert.Equal(("DM", "", false, FakeHub.Repo),
            (sent.Scope.Project, sent.Scope.Org, sent.Scope.AllProjects, sent.Envelope.Cwd));
    }

    [Fact]
    public async Task Views_NoGeneration_Said()
    {
        var hub = new FakeHub { Replies = { ["AtlasHome"] = _ => new AtlasHomeReply { Scope = "all projects" } } };
        var (exit, output, _) = await hub.RunAsync("atlas", "views", "--all-projects");
        Assert.Equal(0, exit);
        Assert.StartsWith("scope: all projects\ngeneration: null\nnote: no Atlas generation yet in this scope (aghub atlas push --config <file> --write, or aghub atlas refresh)", output,
            StringComparison.Ordinal);
        Assert.True(((AtlasHomeRequest)hub.Calls[0].Request).Scope.AllProjects);
    }

    [Fact]
    public async Task View_HandsTheBundleTheSitesAddressAndTheRawSet()
    {
        var hub = Hub(EchoBundle());

        var (exit, output, error) = await hub.RunAsync("atlas", "view", "project", "DM", "component", "Core service",
            "--hide", "file,doc", "--hide", "rule",
            "--hide-edges", "runs", "--effects=-context", "--node", "x y", "--org", "WORK", "--limit", "7", "--asof",
            "2026-10-11T19:00:00Z");

        Assert.Equal((0, ""), (exit, error));
        var sent = (AtlasViewRequest)Assert.Single(hub.Calls).Request;
        Assert.Equal(
            ("project", "WORK",
                DateTimeOffset.Parse("2026-10-11T19:00:00Z", CultureInfo.InvariantCulture).ToUnixTimeMilliseconds()),
            (sent.View, sent.Scope.Org, sent.AsOfUnixMs));
        using var doc = JsonDocument.Parse(output);
        var i = doc.RootElement;
        Assert.Equal("/atlas/project/DM/component/Core%20service", i.GetProperty("path").GetString());
        Assert.Equal("?hide=file,doc,rule&hideEdges=runs&effects=-context&node=x%20y",
            i.GetProperty("search").GetString());
        Assert.Equal(("project DM", 7), (i.GetProperty("scope").GetString(), i.GetProperty("limit").GetInt32()));
        Assert.Equal(
            "aghub atlas view project {path} --hide=file,doc,rule --hide-edges=runs --effects=-context --node \"x y\" --asof 2026-10-11T19:00:00Z --org WORK",
            i.GetProperty("command").GetString());
        Assert.Equal(("41", "2025-10-09T08:53:20.000Z"),
            (i.GetProperty("generation").GetProperty("id").GetString(),
                i.GetProperty("generation").GetProperty("at").GetString()));
        // the site's RawAtlasSet, as setOf builds it from the GraphQL reply
        var set = i.GetProperty("set");
        Assert.Equal(
            """{"ref":"skill:brew","kind":"skill","key":"brew","label":"brew","work":false,"unresolved":false,"attrs":[{"origin":"parser:skills","sourcePath":"s.md","line":3,"json":"{\"a\":1}"}],"sourcePath":"s.md","line":3,"projectKeys":["DM"],"sourceChanged":null,"offSwitch":null}""",
            set.GetProperty("nodes")[0].GetRawText());
        Assert.Equal("""{"path":"s.md","at":"2025-10-09T08:53:20.500Z"}""",
            set.GetProperty("nodes")[1].GetProperty("sourceChanged").GetRawText());
        Assert.Equal(
            """{"id":"QXRsYXNFZGdlOjE=","from":"skill:brew","to":"file:run.ps1","kind":"references","origin":"parser:skills","sourcePath":"s.md","line":7,"attrs":null,"work":false}""",
            set.GetProperty("edges")[0].GetRawText());
        Assert.Equal("""{"nodesCapped":false,"edgesCapped":false,"edgesTotal":1}""",
            set.GetProperty("server").GetRawText());
        Assert.Equal((JsonValueKind.Null, false),
            (set.GetProperty("asOf").ValueKind, set.GetProperty("attrsCapped").GetBoolean()));
    }

    [Fact]
    public async Task View_Json_ThePipesReply_NoNodeNeeded()
    {
        var hub = Hub(Path.Combine(_dir, "no-such.mjs"), Path.Combine(_dir, "no-node.exe"));
        var (exit, output, _) = await hub.RunAsync("atlas", "view", "landscape", "--json");
        Assert.Equal(0, exit);
        Assert.Equal(Reply(), JsonParser.Default.Parse<AtlasViewReply>(output));
    }

    [Fact]
    public async Task View_BundleOrNodeMissing_CouldNotRun()
    {
        var noBundle = await Hub(Path.Combine(_dir, "no-such.mjs")).RunAsync("atlas", "view", "landscape");
        Assert.Equal((2, ""), (noBundle.Exit, noBundle.Out));
        Assert.Contains("the Atlas view bundle", noBundle.Error, StringComparison.Ordinal);
        Assert.Contains("is missing", noBundle.Error, StringComparison.Ordinal);

        var noNode = await Hub(EchoBundle(), Path.Combine(_dir, "no-node.exe")).RunAsync("atlas", "view", "landscape");
        Assert.Equal((2, ""), (noNode.Exit, noNode.Out));
        Assert.Contains("Node could not be started", noNode.Error, StringComparison.Ordinal);

        var failing = Path.Combine(_dir, "fail.mjs");
        File.WriteAllText(failing, "process.stderr.write('atlas-view: broken'); process.exitCode = 1;");
        var failed = await Hub(failing).RunAsync("atlas", "view", "landscape");
        Assert.Equal((2, "", "error: the Atlas view bundle exited 1: atlas-view: broken\n"), failed);
    }

    [Theory]
    [InlineData("atlas view DataModel")]
    [InlineData("atlas view landscape --limit 0")]
    [InlineData("atlas view landscape --asof 2026-10-11")]
    [InlineData("atlas view landscape --asof 2026-10-11T19:00:00")]
    public async Task View_BadArguments_Exit2_NothingAsked(string commandLine)
    {
        var hub = Hub(EchoBundle());
        var (exit, _, error) = await hub.RunAsync(FactVerbTests.Split(commandLine));
        Assert.Equal(2, exit);
        Assert.Empty(hub.Calls);
        if (commandLine.Contains("DataModel", StringComparison.Ordinal))
            Assert.All(["landscape", "project", "dynamic", "deployment", "data-model", "matrix", "decisions", "hooks"],
                v => Assert.Contains($"'{v}'", error, StringComparison.Ordinal));
    }

    /// <summary>The real bundle (web/packages/atlas-cli/dist, built by pnpm --dir web build).</summary>
    [Fact]
    public async Task View_TheRealBundle_DerivesTheLandscape()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "AgentsHub.slnx")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var bundle = Path.Combine(root, "web", "packages", "atlas-cli", "dist", AtlasViewVerbs.BundleName);
        Assert.SkipUnless(File.Exists(bundle), $"{bundle} is not built: pnpm --dir web build");

        var (exit, output, error) = await Hub(bundle).RunAsync("atlas", "view", "landscape", "--limit", "1");

        Assert.Equal((0, ""), (exit, error));
        Assert.StartsWith(
            "view: landscape\nscope: project DM\ngeneration: \"41 at 2025-10-09T08:53:20.000Z\"\ncounts: 1 node in 1 group · 0 edges · View totals · 2 nodes · 1 edge",
            output, StringComparison.Ordinal);
        Assert.Contains("  Skills,skill,brew,\"skill:brew\",0,false,null\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("more:", output, StringComparison.Ordinal);
        Assert.Contains("```mermaid\nflowchart LR\n", output, StringComparison.Ordinal);
    }
}