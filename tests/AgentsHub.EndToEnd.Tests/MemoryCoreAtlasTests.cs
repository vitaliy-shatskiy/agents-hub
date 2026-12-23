using AgentsHub.Atlas;
using AgentsHub.Atlas.Overlay;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Scheduling;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The <c>Atlas</c> rpc over a seeded graph, and the <c>atlas-refresh</c> runner.</summary>
public sealed class MemoryCoreAtlasTests : MemoryCoreTestBase
{
    private string Key(string relative)
    {
        return PathKeys.Canonical(Path.Combine(Repo, relative))!;
    }

    /// <summary>A project referencing another project and two packages, and two scripts of one file name.</summary>
    private async Task SeedAtlasAsync(IServiceProvider s)
    {
        var personal = (await s.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => o.Name == "Personal").Id;
        var cli = new NodeRef("solution-project", Key("src/Tea.Cli/Tea.Cli.csproj"));
        var targets = new[]
        {
            new NodeRef("solution-project", Key("src/Tea.Core/Tea.Core.csproj")),
            new NodeRef("package", "Spectre.Console"),
            new NodeRef("package", "System.CommandLine")
        };
        var graph = s.GetRequiredService<IGraphService>();
        await graph.ReplaceEdgesAsync(personal, "parser:seed", Key("src/Tea.Cli/Tea.Cli.csproj"),
            [.. targets.Select(t => new EdgeDraft(cli, "references", t))], ChangeContext.Hub, Ct,
            [
                new NodeDraft(cli, "Tea.Cli"),
                .. targets.Select(t => new NodeDraft(t, t.Key[(t.Key.LastIndexOf('/') + 1)..]))
            ]);
        var hook = new NodeRef("hook", "Stop:steep");
        var scripts = new[]
            { new NodeRef("script", Key("tools/a/steep.js")), new NodeRef("script", Key("tools/b/steep.js")) };
        await graph.ReplaceEdgesAsync(personal, "parser:seed", Key("settings.json"),
            [.. scripts.Select(t => new EdgeDraft(hook, "runs", t))],
            ChangeContext.Hub, Ct,
            [new NodeDraft(hook, "steep"), .. scripts.Select(t => new NodeDraft(t, "steep.js"))]);
    }

    [Fact]
    public async Task Atlas_DependsOn_OverTheSeededGraph_BoundedAndTruncated()
    {
        var s = await StartAsync();
        await SeedAtlasAsync(s);

        var reply = await Memory(s)
            .Atlas(
                new AtlasRequest { Envelope = Owner, Question = "depends-on", Subject = "Tea.Cli.csproj", Limit = 2 },
                Call());

        Assert.Equal((2, true), (reply.Rows, reply.Truncated));
        var lines = reply.Text.Split('\n');
        Assert.Equal(Toon.Line("subject", $"solution-project:{Key("src/Tea.Cli/Tea.Cli.csproj")}"), lines[0]);
        Assert.Equal("dependsOn[2]{edge,kind,key,label,unresolved}:", lines[1]);
        // by key, ordinal: the project's path key first, then the packages; the third row is left out
        Assert.Equal("  " + string.Join(',',
            new object?[]
                    { "references", "solution-project", Key("src/Tea.Core/Tea.Core.csproj"), "Tea.Core.csproj", false }
                .Select(Toon.Scalar)), lines[2]);
        Assert.Equal("  references,package,Spectre.Console,Spectre.Console,false", lines[3]);
        Assert.Equal("more: 1 not shown", lines[4]);
        var whole = await Memory(s)
            .Atlas(new AtlasRequest { Envelope = Owner, Question = "depends-on", Subject = "Tea.Cli.csproj" }, Call());
        Assert.Equal((3, false), (whole.Rows, whole.Truncated));
    }

    [Fact]
    public async Task Atlas_AmbiguousSubject_NotFound_ListsCandidates()
    {
        var s = await StartAsync();
        await SeedAtlasAsync(s);
        var m = Memory(s);

        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new AtlasRequest { Envelope = Owner, Question = "runs", Subject = "steep.js" }, m.Atlas));

        Assert.Equal(StatusCode.NotFound, ex.StatusCode);
        Assert.Contains("matches 2 nodes", ex.Status.Detail, StringComparison.Ordinal);
        Assert.Contains($"script:{Key("tools/a/steep.js")}", ex.Status.Detail, StringComparison.Ordinal);
        Assert.Contains($"script:{Key("tools/b/steep.js")}", ex.Status.Detail, StringComparison.Ordinal);
        // kind:key resolves it; a question the atlas does not know is refused
        var runs = await m.Atlas(new AtlasRequest { Envelope = Owner, Question = "runs", Subject = "hook:Stop:steep" },
            Call());
        Assert.Equal(2, runs.Rows);
        var bad = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new AtlasRequest { Envelope = Owner, Question = "uses", Subject = "hook:Stop:steep" }, m.Atlas));
        Assert.Equal(StatusCode.FailedPrecondition, bad.StatusCode);
    }

    [Fact]
    public async Task AtlasPush_OwnerOnly_PlanNamesTheRepos_WriteFillsTheAtlas_RefreshSaysWhenPushed()
    {
        var caller = new FixedCaller { Owner = false };
        var s = await StartAsync(caller);
        var m = Memory(s);
        var refused = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new AtlasPushRequest { Envelope = Owner, HarnessOrg = "Personal", Format = AtlasPushLimits.Format },
                m.AtlasPush));
        Assert.Equal(StatusCode.FailedPrecondition, refused.StatusCode);
        Assert.Contains("only the owner pushes the Atlas", refused.Status.Detail, StringComparison.Ordinal);

        caller.Owner = true;
        var personal = (await s.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => o.Name == "Personal").Id;
        var plan = await m.AtlasPush(
            new AtlasPushRequest
            { Envelope = Owner, HarnessOrg = "Personal", Format = AtlasPushLimits.Format }, Call());
        Assert.Equal(personal, plan.HarnessOrgId);
        Assert.Equal([(Repo, personal, "Personal")], plan.Repos.Select(r => (r.Path, r.OrgId, r.Org)));
        Assert.Equal(StatusCode.NotFound, (await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new AtlasPushRequest { Envelope = Owner, HarnessOrg = "Nobody", Format = AtlasPushLimits.Format },
                m.AtlasPush))).StatusCode);

        // one push is many writes under one idempotency key: each is done, none replays the first one's result
        var keyed = Owner;
        keyed.IdempotencyKey = Guid.CreateVersion7().ToString();
        var request = new AtlasPushRequest
        {
            Envelope = keyed, HarnessOrg = "Personal", Format = AtlasPushLimits.Format, Write = true,
            Strings =
            {
                "parser:settings-hooks", Key("settings.json"), "hook", "Stop:steep", "runs", "script",
                Key("tools/steep.js"), "parser:hook-callees", "Stop:pour"
            },
            Slots =
            {
                new AtlasPushSlot
                {
                    OrgId = personal, Origin = 0, SourcePath = 1,
                    Edges = { new AtlasPushEdge { FromKind = 2, FromKey = 3, Kind = 4, ToKind = 5, ToKey = 6 } }
                },
                new AtlasPushSlot
                {
                    OrgId = personal, Origin = 7, SourcePath = 6,
                    Edges = { new AtlasPushEdge { FromKind = 2, FromKey = 8, Kind = 4, ToKind = 5, ToKey = 6 } }
                }
            }
        };
        var written = await m.AtlasPush(request, Call());
        Assert.Equal((2, 2, 0), (written.Slots, written.EdgesAdded, written.Errors.Count));
        Assert.Equal(1,
            (await m.Atlas(new AtlasRequest { Envelope = Owner, Question = "runs", Subject = "hook:Stop:steep" },
                Call())).Rows);
        Assert.Equal(1,
            (await m.Atlas(new AtlasRequest { Envelope = Owner, Question = "runs", Subject = "hook:Stop:pour" },
                Call())).Rows);
        Assert.Equal(2,
            (await m.AtlasPush(
                new AtlasPushRequest { Envelope = Owner, HarnessOrg = "Personal", Format = AtlasPushLimits.Format },
                Call())).AtlasEdges); // the plan counts them
        request.Slots.RemoveAt(1);
        // an index out of range, or an organisation the hub does not hold, refuses the whole push
        request.Slots[0].SourcePath = 99;
        Assert.Equal(StatusCode.FailedPrecondition,
            (await Assert.ThrowsAsync<RpcException>(() => Mapped(request, m.AtlasPush))).StatusCode);
        request.Slots[0].SourcePath = 1;
        request.Slots[0].OrgId = 999;
        Assert.Equal(StatusCode.FailedPrecondition,
            (await Assert.ThrowsAsync<RpcException>(() => Mapped(request, m.AtlasPush))).StatusCode);

        var jobs = s.GetRequiredService<HubJobs>();
        await jobs.SeedAsync(HubJobs.DefaultSeeds, ChangeContext.Hub, Ct);
        var outcome = await jobs.RunNowAsync("atlas-refresh", ChangeContext.Hub, Ct);
        Assert.True(outcome.Ok, outcome.Detail);
        Assert.StartsWith("skipped: pushed by the owner at ", outcome.Detail, StringComparison.Ordinal);
        Assert.Contains("(2 slots, +2/-0 edges, 0 dropped)", outcome.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AtlasPush_TheIndexRunKeepsPushedEdgesOfAFileItCannotSee_ARePushRemovesThem()
    {
        var s = await StartAsync();
        var m = Memory(s);
        var personal = (await s.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => o.Name == "Personal").Id;
        // a pushed file under the hub's index root that is not on disk
        var push = new AtlasPushRequest
        {
            Envelope = Owner, HarnessOrg = "Personal", Format = AtlasPushLimits.Format, Write = true,
            Strings =
            {
                Repo, "parser:settings-hooks", Key("settings.json"), "hook", "Stop:steep", "runs", "script",
                Key("tools/steep.js")
            },
            Trees = { new AtlasPushTree { Path = 0, OrgId = personal } },
            Slots =
            {
                new AtlasPushSlot
                {
                    OrgId = personal, Origin = 1, SourcePath = 2,
                    Edges = { new AtlasPushEdge { FromKind = 3, FromKey = 4, Kind = 5, ToKind = 6, ToKey = 7 } }
                }
            }
        };
        Assert.Equal(1, (await m.AtlasPush(push, Call())).EdgesAdded);
        var runs = new AtlasRequest { Envelope = Owner, Question = "runs", Subject = "hook:Stop:steep" };
        var jobs = s.GetRequiredService<HubJobs>();
        await jobs.SeedAsync(HubJobs.DefaultSeeds, ChangeContext.Hub, Ct);

        var index = await jobs.RunNowAsync("index", ChangeContext.Hub, Ct);

        Assert.True((await m.Atlas(runs, Call())).Rows == 1,
            index.Detail); // looking absent to the hub is no evidence: the owner's edges stay
        var again = await m.AtlasPush(new AtlasPushRequest
        {
            Envelope = Owner, HarnessOrg = "Personal", Format = AtlasPushLimits.Format, Write = true,
            Strings = { Repo }, Trees = { new AtlasPushTree { Path = 0, OrgId = personal } },
            AllowLargeDrop = true // all of the one pushed edge: more than half
        }, Call());
        Assert.Equal((1, 1), (again.SlotsDropped, again.EdgesRemoved)); // only a push without the file removes them
        Assert.Equal(0, (await m.Atlas(runs, Call())).Rows);
    }

    [Fact]
    public async Task AtlasPush_OverTheSharedCap_Refused_NothingWritten()
    {
        var s = await StartAsync();
        var personal = (await s.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => o.Name == "Personal").Id;
        var request = new AtlasPushRequest
        {
            Envelope = Owner, HarnessOrg = "Personal", Format = AtlasPushLimits.Format, Write = true,
            Strings =
            {
                "parser:settings-hooks", Key("settings.json"), "hook", "Stop:steep", "runs", "script",
                Key("tools/steep.js"),
                new string('x', AtlasPushLimits.MaxRequestBytes)
            },
            Slots =
            {
                new AtlasPushSlot
                {
                    OrgId = personal, Origin = 0, SourcePath = 1,
                    Edges = { new AtlasPushEdge { FromKind = 2, FromKey = 3, Kind = 4, ToKind = 5, ToKey = 6 } }
                }
            }
        };

        var ex = await Assert.ThrowsAsync<RpcException>(() => Mapped(request, Memory(s).AtlasPush));

        Assert.Equal(StatusCode.FailedPrecondition, ex.StatusCode);
        Assert.Contains($"over the {AtlasPushLimits.MaxRequestBytes} byte cap", ex.Status.Detail,
            StringComparison.Ordinal);
        Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM graph_Edge"));
    }

    [Fact]
    public async Task AtlasPush_ToAHubThatReadsTheAtlasItself_Refused()
    {
        var s = await StartAsync(extra: new Dictionary<string, string?>
        {
            ["Atlas:LandscapeConfig"] = Path.Combine(Root, "landscape.config.local.json"),
            ["Atlas:HarnessOrg"] = "Personal"
        });

        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new AtlasPushRequest { Envelope = Owner, HarnessOrg = "Personal", Format = AtlasPushLimits.Format },
                Memory(s).AtlasPush));

        Assert.Equal(StatusCode.FailedPrecondition, ex.StatusCode);
        Assert.Contains("configured to read the Atlas itself", ex.Status.Detail, StringComparison.Ordinal);
    }

    /// <summary>A root whose organisation the hub does not hold is never read or written, and is reported.</summary>
    [Fact]
    public async Task AtlasRefresh_CommitOverlay_ARepositoryInItsRootsOrganisation_AnUnknownOrganisationLeftOutAndSaid()
    {
        var history = new OneFileCommitted();
        var (elsewhere, cards) = (Path.Combine(Root, "elsewhere"), Path.Combine(Root, "memory-elsewhere"));
        Directory.CreateDirectory(elsewhere);
        Directory.CreateDirectory(cards);
        var s = await StartAsync(extra: new Dictionary<string, string?>
        {
            ["Memory:Roots:1:Path"] = cards, ["Memory:Roots:1:Org"] = "Nobody", ["Memory:Roots:1:RepoPath"] = elsewhere
        }, configure: c => c.AddSingleton<ICommitHistory>(history));
        var jobs = s.GetRequiredService<HubJobs>();
        await jobs.SeedAsync(HubJobs.DefaultSeeds, ChangeContext.Hub, Ct);

        var outcome = await jobs.RunNowAsync("atlas-refresh", ChangeContext.Hub, Ct);

        Assert.True(outcome.Ok, outcome.Detail);
        Assert.Contains("; commit overlay: 1 files", outcome.Detail, StringComparison.Ordinal);
        Assert.Contains(
            $"commit overlay: {elsewhere}: organisation Nobody is not in the hub; the repository is left out",
            outcome.Detail, StringComparison.Ordinal);
        Assert.Equal([(Repo, Repo)],
            history.Asked); // the one repository whose organisation is known, and it alone may be read
        var orgs = await s.GetRequiredService<IUbtService>().OrgsAsync(Ct);
        var rows = (await s.GetRequiredService<IGraphService>().ParsedSetAsync([CommitCounts.Origin], null,
            [.. orgs.Select(o => o.Id)], AtlasViews.NodeCap, 1, Ct)).Nodes;
        var file = Assert.Single(rows);
        Assert.Equal((new NodeRef("file", Key("src/Pot.cs")), orgs.Single(o => o.Name == "Personal").Id),
            (file.Node.Ref, file.Node.OrgId));
    }

    [Fact]
    public async Task AtlasRefresh_Seeded_WithoutAnIndexer_SkipsWithTheReason()
    {
        var s = await StartAsync();
        var jobs = s.GetRequiredService<HubJobs>();

        var report = await jobs.SeedAsync(HubJobs.DefaultSeeds, ChangeContext.Hub, Ct);
        var outcome = await jobs.RunNowAsync("atlas-refresh", ChangeContext.Hub, Ct);

        Assert.Contains("atlas-refresh", report.Upserted);
        Assert.DoesNotContain("atlas-refresh", report.Skipped);
        Assert.True(outcome.Ok, outcome.Detail);
        Assert.StartsWith("skipped: no indexer on this hub", outcome.Detail, StringComparison.Ordinal);
        Assert.Contains("aghub atlas push --config <file> --write", outcome.Detail, StringComparison.Ordinal);
    }

    /// <summary>Lists one file committed now for every repository asked about.</summary>
    private sealed class OneFileCommitted : ICommitHistory
    {
        public List<(string Repository, string Known)> Asked { get; } = [];

        public Task<RepositoryCommits> CommitDaysAsync(string repository, DateTimeOffset since,
            IReadOnlyCollection<string> repositories, CancellationToken ct)
        {
            Asked.Add((repository, string.Join('|', repositories)));
            var now = DateTimeOffset.UtcNow;
            return Task.FromResult(new RepositoryCommits(repository, since,
                [new FileCommits("src/Pot.cs", now, [DateOnly.FromDateTime(now.UtcDateTime)])], false, 0, null));
        }
    }
}
