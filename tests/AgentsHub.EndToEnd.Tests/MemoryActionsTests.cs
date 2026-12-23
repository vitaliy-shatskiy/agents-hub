using System.Globalization;
using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Graph;
using AgentsHub.Memory;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Scheduling;
using AgentsHub.Search;
using AgentsHub.Search.Embeddings;
using AgentsHub.Site;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Grpc.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using GraphQLException = HotChocolate.GraphQLException;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The pipe and the site run one orchestration; the owner rule takes an elevated pipe caller or a step-up grant of
///     this session for this action and subject.
/// </summary>
public sealed partial class MemoryActionsTests : IAsyncDisposable
{
    private const string Cited = "Builds follow DM-1 and docs/build.md, see [[build-etiquette]].";

    private readonly List<Hub> _hubs = [];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        foreach (var hub in _hubs)
        {
            await hub.Services.DisposeAsync();
            TempDirs.DeleteTree(hub.Root);
        }
    }

    private static ServerCallContext Call()
    {
        return new ReplayCallContext("test", Ct);
    }

    /// <summary>A personal project with one memory root holding one invented card.</summary>
    private async Task<Hub> StartAsync(bool owner = true, bool memory = true, string memoryDir = "memory",
        IReadOnlyDictionary<string, string?>? extra = null)
    {
        var root = Directory.CreateTempSubdirectory("aghub-actions-").FullName;
        var dir = Path.Combine(root, memoryDir);
        var repo = Path.Combine(root, "repo");
        Directory.CreateDirectory(repo);
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(Path.Combine(root, "data"));
        await File.WriteAllTextAsync(Path.Combine(dir, "build-etiquette.md"),
            "---\nname: build-etiquette\ndescription: How builds run on the shared machine\nmetadata:\n  type: feedback\n---\n\n"
            + "Run builds with nice on the shared machine.\n**Why:** others build at the same time.\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(dir, "MEMORY.md"),
            "# Memory\n\n- [Build etiquette](build-etiquette.md) - builds\n", Ct);
        var settings = new Dictionary<string, string?>
        {
            ["Hub:DataPath"] = Path.Combine(root, "data", "hub.db"),
            ["Hub:PipeName"] = $"agents-hub-test-{Guid.NewGuid():N}",
            ["Memory:Enabled"] = memory ? "true" : "false",
            ["Graph:Enabled"] = "true",
            ["Search:Enabled"] = memory ? "true" : "false",
            ["Scheduling:Enabled"] = memory ? "true" : "false"
        };
        if (memory)
        {
            settings["Memory:Roots:0:Path"] = dir;
            settings["Memory:Roots:0:Org"] = "Personal";
            settings["Memory:Roots:0:ProjectKey"] = "DM";
            settings["Memory:Roots:0:RepoPath"] = repo;
            settings["Memory:CheckRoots:0"] = repo;
        }

        var config = new ConfigurationBuilder().AddInMemoryCollection(settings)
            .AddInMemoryCollection(extra ?? new Dictionary<string, string?>()).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        Program.AddHubServices(services, config);
        var caller = new TestCaller { Owner = owner };
        services.AddSingleton<ICallerIdentity>(caller);
        var provider = services.BuildServiceProvider();
        var hub = new Hub(root, dir, provider, caller);
        _hubs.Add(hub);
        await ((IHostedLifecycleService)provider.GetServices<IHostedService>()
            .Single(h => h.GetType().Name == "HubMigration")).StartingAsync(Ct);
        await provider.GetRequiredService<IUbtService>().AddProjectAsync(
            new NewProject("Personal", DataClass.Personal, "DM", "Demo", repo), ChangeContext.Owner, Ct);
        return hub;
    }

    /// <summary>A flip needs one memory-rescan run.</summary>
    private static async Task ImportAsync(Hub hub)
    {
        await hub.Grpc.MemoryImport(new MemoryImportRequest { Envelope = hub.Owner }, Call());
        await hub.Services.GetServices<IHostedService>().OfType<SchedulerService>().Single().StartAsync(Ct);
        var jobs = hub.Services.GetRequiredService<IHubJobs>();
        Assert.True((await jobs.RunNowAsync(MemoryRescanJob.JobKind, ChangeContext.Owner, Ct)).Ok);
    }

    private static async Task<List<string>> RowsAsync(Hub hub, string sql)
    {
        await using var conn = HubDb.Open(new HubDbOptions { Path = hub.DbPath }, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var rows = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync(Ct);
        while (await r.ReadAsync(Ct))
        {
            var cells = new string[r.FieldCount];
            for (var i = 0; i < r.FieldCount; i++)
                cells[i] = r.IsDBNull(i) ? "null" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)!;
            rows.Add(string.Join(" | ", cells));
        }

        return rows;
    }

    /// <summary>The hub's temp root is replaced, so two hubs compare.</summary>
    private static async Task<List<string>> GraphAsync(Hub hub)
    {
        var rows = await RowsAsync(hub,
            "SELECT 'node', Kind, Key, Label, IsUnresolved, IsRemoved FROM graph_Node ORDER BY Kind, Key");
        rows.AddRange((await RowsAsync(hub,
                "SELECT 'edge', f.Kind || ':' || f.Key, t.Kind || ':' || t.Key, e.Kind, e.Origin, e.IsRemoved FROM graph_Edge e "
                + "JOIN graph_Node f ON f.Id = e.FromId JOIN graph_Node t ON t.Id = e.ToId"))
            .Order(StringComparer.Ordinal));
        return
        [
            .. rows.Select(r => r.Replace(hub.Root, "<root>", StringComparison.OrdinalIgnoreCase)
                .Replace(hub.Root.Replace('\\', '/'), "<root>", StringComparison.OrdinalIgnoreCase))
        ];
    }

    [Fact]
    public async Task MemoryActions_Update_WritesGraphAndCards_SameAsPipe()
    {
        var pipe = await StartAsync();
        var site = await StartAsync();
        foreach (var hub in new[] { pipe, site })
        {
            await ImportAsync(hub);
            await hub.Grpc.Flip(new FlipRequest { Envelope = hub.Owner, Directory = hub.MemoryDir }, Call());
            await hub.Grpc.FactAdd(new FactAddRequest { Envelope = hub.Owner, Type = "project", Text = Cited }, Call());
        }

        var card = (await pipe.Grpc.FactList(new FactListRequest { Envelope = pipe.Owner, Type = "feedback" }, Call()))
            .Facts.Single();
        var loose = (await pipe.Grpc.FactList(new FactListRequest { Envelope = pipe.Owner, Type = "project" }, Call()))
            .Facts.Single();

        await pipe.Grpc.FactUpdate(
            new FactUpdateRequest
            {
                Envelope = pipe.Owner, Fact = card.DisplayId, ExpectedRevision = card.Revision,
                Text = "Run builds with nice -n 10."
            }, Call());
        await pipe.Grpc.FactUpdate(
            new FactUpdateRequest
            {
                Envelope = pipe.Owner, Fact = loose.DisplayId, ExpectedRevision = loose.Revision,
                Text = "Builds follow DM-2 and docs/ci.md."
            }, Call());
        var from = (await site.Services.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single();
        var ctx = ChangeContext.Owner;
        var siteCard = await site.Actions.UpdateFactAsync(FactRef.Parse(card.DisplayId),
            new FactPatch("Run builds with nice -n 10."), card.Revision, from, ctx, Ct);
        var siteLoose = await site.Actions.UpdateFactAsync(FactRef.Parse(loose.DisplayId),
            new FactPatch("Builds follow DM-2 and docs/ci.md."), loose.Revision, from, ctx, Ct);

        Assert.NotEqual(card.Id, siteCard.Id);
        Assert.NotEqual(loose.Id, siteLoose.Id);
        Assert.Equal(await File.ReadAllBytesAsync(pipe.Etiquette, Ct),
            await File.ReadAllBytesAsync(site.Etiquette, Ct));
        Assert.Contains("Run builds with nice -n 10.", await File.ReadAllTextAsync(site.Etiquette, Ct),
            StringComparison.Ordinal);
        var graph = await GraphAsync(site);
        Assert.Equal(await GraphAsync(pipe), graph);
        // the new wording has its node and citations; the old one's citations ended
        Assert.Contains(graph,
            r => r.StartsWith($"node | fact | {new FactRef(siteLoose.Id)} |", StringComparison.Ordinal));
        Assert.Contains(graph,
            r => r.StartsWith($"edge | fact:{new FactRef(siteLoose.Id)} |", StringComparison.Ordinal) &&
                 r.EndsWith("| 0", StringComparison.Ordinal));
        Assert.DoesNotContain(graph,
            r => r.StartsWith($"edge | fact:{loose.DisplayId} |", StringComparison.Ordinal) &&
                 r.EndsWith("| 0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MemoryActions_Retire_ReturnsCardsLeft_ClearsCitations()
    {
        var hub = await StartAsync();
        await ImportAsync(hub);
        await hub.Grpc.Flip(new FlipRequest { Envelope = hub.Owner, Directory = hub.MemoryDir }, Call());
        var from = (await hub.Services.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single();
        var loose = await hub.Actions.AddFactAsync(new NewFact(from.OrgId, from.Id, FactType.Project, Cited), from,
            ChangeContext.Owner, Ct);
        var card = (await hub.Grpc.FactList(new FactListRequest { Envelope = hub.Owner, Type = "feedback" }, Call()))
            .Facts.Single();
        var cited = $"edge | fact:{new FactRef(loose.Id)} |";
        Assert.Contains(await GraphAsync(hub),
            r => r.StartsWith(cited, StringComparison.Ordinal) && r.EndsWith("| 0", StringComparison.Ordinal));

        var leftLoose = await hub.Actions.RetireFactAsync(new FactRef(loose.Id), "obsolete", loose.Revision, from,
            ChangeContext.Owner, Ct);
        var leftCard =
            await hub.Actions.RetireFactAsync(FactRef.Parse(card.DisplayId), null, null, from, ChangeContext.Owner, Ct);

        Assert.Empty(leftLoose);
        Assert.Equal(Path.GetFullPath(hub.Etiquette), Path.GetFullPath(Assert.Single(leftCard)), true);
        Assert.DoesNotContain(await GraphAsync(hub),
            r => r.StartsWith(cited, StringComparison.Ordinal) && r.EndsWith("| 0", StringComparison.Ordinal));
        Assert.DoesNotContain(card.Text, await File.ReadAllTextAsync(hub.Etiquette, Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MemoryActions_FromWorkProject_PersonalFact_Refused()
    {
        var hub = await StartAsync();
        var ubt = hub.Services.GetRequiredService<IUbtService>();
        var workRepo = Path.Combine(hub.Root, "work");
        Directory.CreateDirectory(workRepo);
        await ubt.AddProjectAsync(new NewProject("Acme", DataClass.Work, "WK", "Work", workRepo), ChangeContext.Owner,
            Ct);
        var work = (await ubt.ProjectsAsync(Ct)).Single(p => p.Key == "WK");
        var fact = (await hub.Grpc.FactAdd(
                new FactAddRequest
                { Envelope = hub.Owner, Type = "feedback", Text = "Prefers short answers." }, Call()))
            .Fact;
        var sentence =
            $"{fact.DisplayId} is a personal fact and WK is a work project: it is read-only here; change it from a personal project";

        var update = await Assert.ThrowsAsync<RefusedException>(() =>
            hub.Actions.UpdateFactAsync(FactRef.Parse(fact.DisplayId), new FactPatch("Prefers long answers."),
                fact.Revision, work, ChangeContext.Owner, Ct));
        var retire = await Assert.ThrowsAsync<RefusedException>(() =>
            hub.Actions.RetireFactAsync(FactRef.Parse(fact.DisplayId), null, fact.Revision, work, ChangeContext.Owner,
                Ct));

        Assert.Equal(sentence, update.Message);
        Assert.Equal(sentence, retire.Message);
        Assert.Equal("Prefers short answers.",
            (await hub.Grpc.FactShow(new FactShowRequest { Envelope = hub.Owner, Fact = fact.DisplayId }, Call())).Fact
            .Text);
    }

    [Fact]
    public async Task FactExpiry_OverThePipe_SetShownChangedCleared()
    {
        var hub = await StartAsync();
        var at = new DateTimeOffset(2030, 1, 2, 3, 4, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var fact = (await hub.Grpc.FactAdd(
                new FactAddRequest
                { Envelope = hub.Owner, Type = "feedback", Text = "The trial runs to 2030.", ExpiresAt = at },
                Call()))
            .Fact;
        Assert.Equal((true, at), (fact.HasExpiresAt, fact.ExpiresAt));
        var moved = (await hub.Grpc.FactUpdate(
            new FactUpdateRequest
            {
                Envelope = hub.Owner, Fact = fact.DisplayId, ExpectedRevision = fact.Revision, ExpiresAt = at + 1000
            }, Call())).Fact;
        Assert.Equal((fact.DisplayId, at + 1000), (moved.DisplayId, moved.ExpiresAt));
        var cleared =
            (await hub.Grpc.FactUpdate(
                new FactUpdateRequest
                { Envelope = hub.Owner, Fact = fact.DisplayId, ExpectedRevision = moved.Revision, ExpiresAt = 0 },
                Call())).Fact;
        Assert.False(cleared.HasExpiresAt);
        Assert.False(
            (await hub.Grpc.FactShow(new FactShowRequest { Envelope = hub.Owner, Fact = fact.DisplayId }, Call())).Fact
            .HasExpiresAt);

        // past its expiry
        const long past = 1000; // 1970, past for any clock the hub runs on
        var old = (await hub.Grpc.FactAdd(
                new FactAddRequest
                { Envelope = hub.Owner, Type = "feedback", Text = "The 1970 trial is on.", ExpiresAt = past },
                Call()))
            .Fact;
        Assert.Equal(past,
            (await hub.Grpc.FactShow(new FactShowRequest { Envelope = hub.Owner, Fact = old.DisplayId }, Call())).Fact
            .AgedSince);
        var aged = await hub.Grpc.FactList(new FactListRequest { Envelope = hub.Owner, Aged = true }, Call());
        Assert.Equal([(old.DisplayId, past)], aged.Facts.Select(f => (f.DisplayId, f.AgedSince)));
    }

    [Fact]
    public async Task MemoryActions_Switch_FourSteps_ZeroWritten()
    {
        var hub = await StartAsync();
        await ImportAsync(hub);
        var files = Directory.GetFiles(hub.MemoryDir).Order(StringComparer.Ordinal).ToList();
        var before = files.Select(f => (File.ReadAllBytes(f), File.GetLastWriteTimeUtc(f))).ToList();
        var steps = new List<FlipStep>();

        var view = await hub.Actions.SwitchAsync(new OwnerProof.Pipe(Call()), hub.MemoryDir, ChangeContext.Owner,
            steps.Add, Ct);

        Assert.Equal(DirectoryState.Flipped, view.State);
        Assert.Equal([FlipStep.Compare, FlipStep.Hold, FlipStep.MarkOwned, FlipStep.Write], steps);
        Assert.Empty(view.NotWritten);
        Assert.Equal(files, Directory.GetFiles(hub.MemoryDir).Order(StringComparer.Ordinal).ToList());
        for (var i = 0; i < files.Count; i++)
        {
            Assert.Equal(before[i].Item1, await File.ReadAllBytesAsync(files[i], Ct));
            Assert.Equal(before[i].Item2, File.GetLastWriteTimeUtc(files[i]));
        }
    }

    [Fact]
    public async Task MemoryActions_Switch_WithoutProof_CannotRun()
    {
        var hub = await StartAsync();
        await ImportAsync(hub);
        // from here the pipe's caller is not the owner
        hub.Caller.Owner = false;
        var counting = new CountingDirectories(hub.Services.GetRequiredService<IMemoryDirectories>());
        var actions = hub.ActionsOver(counting);

        var unknown = await Assert.ThrowsAsync<GraphQLException>(() =>
            actions.SwitchAsync(new OwnerProof.StepUp("no-such-grant", "s1"), hub.MemoryDir, ChangeContext.Owner, null,
                Ct));
        var signedIn = await Assert.ThrowsAsync<GraphQLException>(() =>
            actions.SwitchAsync(new OwnerProof.SignedIn("s1"), hub.MemoryDir, ChangeContext.Owner, null, Ct));
        var back = await Assert.ThrowsAsync<GraphQLException>(() =>
            actions.SwitchBackAsync(new OwnerProof.StepUp("no-such-grant", "s1"), hub.MemoryDir, ChangeContext.Owner,
                Ct));
        await Assert.ThrowsAsync<RefusedException>(() =>
            actions.SwitchAsync(new OwnerProof.Pipe(Call()), hub.MemoryDir, ChangeContext.Owner, null, Ct));

        Assert.All(new[] { unknown, signedIn, back }, e => Assert.Equal(OwnerRule.StepUpRequired, e.Errors[0].Code));
        Assert.Equal(0, counting.Flips);
        Assert.Equal("shadow",
            (await hub.Grpc.FlipState(new FlipRequest { Envelope = hub.Owner, Directory = hub.MemoryDir }, Call()))
            .Directories.Single().State);
    }

    [Fact]
    public async Task MemoryActions_ResolveAndDismiss_PipeNotOwner_Refused_SiteSignedIn_Runs()
    {
        var hub = await StartAsync(false);
        var a = (await hub.Grpc.FactAdd(
            new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers short answers." }, Call())).Fact;
        var b = (await hub.Grpc.FactAdd(
            new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers brief answers." }, Call())).Fact;
        var (fa, fb) = (FactRef.Parse(a.DisplayId), FactRef.Parse(b.DisplayId));
        var memory = hub.Services.GetRequiredService<IMemoryService>();

        var dismiss = await Assert.ThrowsAsync<RefusedException>(() =>
            hub.Actions.DismissSimilarAsync(new OwnerProof.Pipe(Call()), fa, fb, ChangeContext.Owner, Ct));
        var resolve = await Assert.ThrowsAsync<RefusedException>(() =>
            hub.Actions.ResolveConflictAsync(new OwnerProof.Pipe(Call()), 1, ConflictChoice.KeepFile, 0,
                ChangeContext.Owner, Ct));
        await Assert.ThrowsAsync<RefusedException>(() =>
            hub.Actions.DismissSimilarAsync(new OwnerProof.SignedIn(""), fa, fb, ChangeContext.Owner, Ct));
        Assert.Empty(await memory.DismissedPairsAsync([(fa.Id, fb.Id)], Ct));

        await hub.Actions.DismissSimilarAsync(new OwnerProof.SignedIn("s1"), fa, fb, ChangeContext.Owner, Ct);

        Assert.Contains("only the owner keeps similar facts apart", dismiss.Message, StringComparison.Ordinal);
        Assert.Contains("only the owner resolves a memory conflict", resolve.Message, StringComparison.Ordinal);
        Assert.Single(await memory.DismissedPairsAsync([(fa.Id, fb.Id)], Ct));
    }

    [Fact]
    public void OwnerRule_Site_RequiresGrant_ForThisDirectoryActionSession()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var grants = new StepUpGrants(time);
        var rule = new OwnerRule(new TestCaller(), grants);
        var (keyA, keyB) = (MemoryActions.DirectoryKey(Path.Combine(Path.GetTempPath(), "mem-a")),
            MemoryActions.DirectoryKey(Path.Combine(Path.GetTempPath(), "mem-b")));
        var g = grants.Issue(OwnerActions.SwitchDirectory, keyA, "s1");

        void Require(string grant, string session, string action, string key)
        {
            rule.Require(new OwnerProof.StepUp(grant, session), action, key, "flips a memory directory",
                "aghub memory flip --dir <path> --write",
                "switch a memory directory");
        }

        Assert.Throws<GraphQLException>(() => Require(g, "s1", OwnerActions.SwitchDirectory, keyB));
        Assert.Throws<GraphQLException>(() => Require(g, "s1", OwnerActions.SwitchBackDirectory, keyA));
        Assert.Throws<GraphQLException>(() => Require(g, "s2", OwnerActions.SwitchDirectory, keyA));
        Require(g, "s1", OwnerActions.SwitchDirectory, keyA);
        Assert.Throws<GraphQLException>(() => Require(g, "s1", OwnerActions.SwitchDirectory, keyA));
        // a grant past its lifetime
        var late = grants.Issue(OwnerActions.SwitchDirectory, keyA, "s1");
        time.Advance(StepUpGrants.Lifetime + TimeSpan.FromMilliseconds(1));
        Assert.Throws<GraphQLException>(() => Require(late, "s1", OwnerActions.SwitchDirectory, keyA));
    }

    [Fact]
    public void OwnerRule_Site_ErrorCode_StepUpRequired()
    {
        var rule = new OwnerRule(new TestCaller(), new StepUpGrants(TimeProvider.System));

        var e = Assert.Throws<GraphQLException>(() =>
            rule.Require(new OwnerProof.StepUp("x", "s1"), OwnerActions.SwitchDirectory, "c:\\mem",
                "flips a memory directory", "aghub memory flip --dir <path> --write",
                "switch a memory directory"));

        Assert.Equal("STEP_UP_REQUIRED", Assert.Single(e.Errors).Code);
        Assert.Equal("Confirm with your passkey to switch a memory directory.", e.Errors[0].Message);
    }

    [Fact]
    public void OwnerRule_Pipe_IgnoresAnyGrant()
    {
        var grants = new StepUpGrants(TimeProvider.System);
        var rule = new OwnerRule(new TestCaller { Owner = false }, grants);
        var g = grants.Issue(OwnerActions.SwitchDirectory, "c:\\mem", "s1");

        var refused = Assert.Throws<RefusedException>(() =>
            rule.Require(new OwnerProof.Pipe(Call()), OwnerActions.SwitchDirectory, "c:\\mem",
                "flips a memory directory", "aghub memory flip --dir <path> --write",
                "switch a memory directory"));

        Assert.Equal(
            "only the owner flips a memory directory: run aghub memory flip --dir <path> --write from an elevated terminal of the owner's account",
            refused.Message);
        // the grant was not consumed: its own session can still use it
        Assert.True(grants.Consume(g, OwnerActions.SwitchDirectory, "c:\\mem", "s1"));
    }

    [Fact]
    public async Task MemoryOff_CoreBuilds_SiteEnrollAndAtlasPushServed_MemoryRpcsSayNotEnabled()
    {
        var hub = await StartAsync(memory: false);
        // SiteEnroll asks the site's port; the rpc needs no memory service
        var grpc = new MemoryGrpcService(hub.Services.GetRequiredService<IUbtService>(),
            hub.Services.GetRequiredService<OwnerRule>(),
            hub.Services.GetRequiredService<MemoryConfig>(), hub.Services,
            site: hub.Services.GetRequiredService<ISiteService>(),
            siteOptions: new SiteOptions(5199, hub.Root), atlasPush: hub.Services.GetService<AtlasPushService>());

        Assert.Null(hub.Services.GetService<MemoryActions>());
        Assert.Null(hub.Services.GetService<IMemoryService>());
        var enroll = await grpc.SiteEnroll(new SiteEnrollRequest { Envelope = hub.Owner }, Call());
        var push = await grpc.AtlasPush(
            new AtlasPushRequest { HarnessOrg = "Personal", Format = AtlasPushLimits.Format }, Call());
        var add = await Assert.ThrowsAsync<RpcException>(() =>
            hub.Grpc.FactAdd(new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "x" }, Call()));
        var flip = await Assert.ThrowsAsync<RpcException>(() =>
            hub.Grpc.Flip(new FlipRequest { Envelope = hub.Owner, Directory = hub.MemoryDir }, Call()));
        var import = await Assert.ThrowsAsync<RpcException>(() =>
            hub.Grpc.MemoryImport(new MemoryImportRequest { Envelope = hub.Owner }, Call()));

        Assert.NotEmpty(enroll.Token);
        Assert.True(push.HarnessOrgId > 0);
        Assert.All(new[] { add, flip, import }, e =>
        {
            Assert.Equal(StatusCode.Unimplemented, e.StatusCode);
            Assert.StartsWith("memory is not enabled on this hub", e.Status.Detail, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AddHubServices_ResolvesOwnerRuleAndStepUpGrants_WithoutTheSite()
    {
        var hub = await StartAsync();

        var rule = hub.Services.GetRequiredService<OwnerRule>();
        var grants = hub.Services.GetRequiredService<IStepUpGrants>();
        var g = grants.Issue(OwnerActions.MergeFacts, "F-1+F-2", "s1");

        rule.Require(new OwnerProof.StepUp(g, "s1"), OwnerActions.MergeFacts, "F-1+F-2", "merges facts (D96)",
            "aghub memory merge <F> <F> --write", "merge facts");
        Assert.Same(grants, hub.Services.GetRequiredService<IStepUpGrants>());
        Assert.NotNull(hub.Services.GetRequiredService<MemoryActions>());
    }

    [Fact]
    public void DirectoryKey_CaseAndSeparatorAliases_SameKey()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "paths that differ in case only are aliases on Windows");

        Assert.Equal(MemoryActions.DirectoryKey("C:\\Mem\\Dir\\"), MemoryActions.DirectoryKey("c:\\mem\\dir"));
        Assert.Equal("c:\\mem\\dir", MemoryActions.DirectoryKey("C:/Mem/Dir/"));
    }

    [Fact]
    public async Task StoredPath_NonAsciiCapital_FindsTheDirectory()
    {
        var hub = await StartAsync(memoryDir: "Ärger");
        await ImportAsync(hub);
        var stored = Assert.Single(await hub.Services.GetRequiredService<IMemoryDirectories>().ListAsync(Ct)).Path;
        var key = MemoryActions.DirectoryKey(hub.MemoryDir);

        Assert.Equal(stored, await hub.Actions.StoredPathAsync(key, Ct));
        Assert.Equal(stored,
            await hub.Actions.StoredPathAsync(MemoryActions.DirectoryKey(hub.MemoryDir + Path.DirectorySeparatorChar),
                Ct));
        Assert.Null(await hub.Actions.StoredPathAsync(MemoryActions.DirectoryKey(Path.Combine(hub.Root, "elsewhere")),
            Ct));
        if (OperatingSystem.IsWindows())
            // the key itself is no path to act on: the store's case-insensitive match folds ASCII only
            await Assert.ThrowsAsync<NotFoundException>(() =>
                hub.Actions.SwitchAsync(new OwnerProof.Pipe(Call()), key, ChangeContext.Owner, null, Ct));
        var view = await hub.Actions.SwitchAsync(new OwnerProof.Pipe(Call()),
            (await hub.Actions.StoredPathAsync(key, Ct))!, ChangeContext.Owner, null, Ct);
        Assert.Equal(DirectoryState.Flipped, view.State);
    }

    [Fact]
    public async Task StoredPath_ConfiguredRootNotImported_IsTheConfiguredPath()
    {
        var hub = await StartAsync();
        var configured = hub.Services.GetRequiredService<MemoryConfig>().Roots.Single().Path;
        var alias = OperatingSystem.IsWindows() ? hub.MemoryDir.ToUpperInvariant() : hub.MemoryDir;

        Assert.Equal(configured, await hub.Actions.StoredPathAsync(MemoryActions.DirectoryKey(alias), Ct));
    }

    [Fact]
    public async Task MemoryActions_Import_SiteProof_GrantForThisDirectoryOnly_OneRootOnly()
    {
        var other = Path.Combine(Path.GetTempPath(), $"aghub-actions-other-{Guid.NewGuid():N}");
        Directory.CreateDirectory(other);
        try
        {
            var hub = await StartAsync(extra: new Dictionary<string, string?>
            { ["Memory:Roots:1:Path"] = other, ["Memory:Roots:1:Org"] = "Personal" });
            var grants = hub.Services.GetRequiredService<IStepUpGrants>();
            var directories = hub.Services.GetRequiredService<IMemoryDirectories>();
            var otherGrant = grants.Issue(OwnerActions.ImportDirectory, MemoryActions.DirectoryKey(other), "s1");
            // a grant of no subject cannot be had from /auth/stepup; issued here, it reaches the one-root check behind the grant
            var noSubject = grants.Issue(OwnerActions.ImportDirectory, "", "s1");

            var wrong = await Assert.ThrowsAsync<GraphQLException>(() =>
                hub.Actions.ImportAsync(new OwnerProof.StepUp(otherGrant, "s1"), [hub.MemoryDir], false,
                    ChangeContext.Owner, Ct));
            var two = await Assert.ThrowsAsync<RefusedException>(() =>
                hub.Actions.ImportAsync(new OwnerProof.StepUp(noSubject, "s1"), [hub.MemoryDir, other], false,
                    ChangeContext.Owner, Ct));
            Assert.Empty(await directories.ListAsync(Ct));
            var right = grants.Issue(OwnerActions.ImportDirectory, MemoryActions.DirectoryKey(hub.MemoryDir), "s1");
            var report = await hub.Actions.ImportAsync(new OwnerProof.StepUp(right, "s1"), [hub.MemoryDir], false,
                ChangeContext.Owner, Ct);

            Assert.Equal(OwnerRule.StepUpRequired, wrong.Errors[0].Code);
            Assert.Equal("Confirm with your passkey to import a memory directory.", wrong.Errors[0].Message);
            Assert.Equal("an import from the site names one directory", two.Message);
            Assert.Equal(1, report.Cards);
            Assert.Single(await directories.ListAsync(Ct));
        }
        finally
        {
            TempDirs.DeleteTree(other);
        }
    }

    [Fact]
    public async Task MemoryActions_Merge_SiteProof_GrantForThisPairOnly_SignedInNotEnough()
    {
        var hub = await StartAsync();
        var grants = hub.Services.GetRequiredService<IStepUpGrants>();
        var a = (await hub.Grpc.FactAdd(
                new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers short answers." }, Call()))
            .Fact
            .DisplayId;
        var b = (await hub.Grpc.FactAdd(
                new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers brief answers." }, Call()))
            .Fact
            .DisplayId;
        var c = (await hub.Grpc.FactAdd(
                new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers terse answers." }, Call()))
            .Fact
            .DisplayId;
        var otherPair = grants.Issue(OwnerActions.MergeFacts, $"{a}+{c}", "s1");

        var wrong = await Assert.ThrowsAsync<GraphQLException>(() =>
            hub.Actions.MergeAsync(new OwnerProof.StepUp(otherPair, "s1"), FactRef.Parse(a), FactRef.Parse(b),
                ChangeContext.Owner, Ct));
        var signedIn = await Assert.ThrowsAsync<GraphQLException>(() =>
            hub.Actions.MergeAsync(new OwnerProof.SignedIn("s1"), FactRef.Parse(a), FactRef.Parse(b),
                ChangeContext.Owner, Ct));
        Assert.False((await hub.Grpc.FactShow(new FactShowRequest { Envelope = hub.Owner, Fact = b }, Call())).Fact
            .HasMergedIntoId);
        // the right pair, named in either order
        var right = grants.Issue(OwnerActions.MergeFacts, $"{a}+{b}", "s1");
        var kept = await hub.Actions.MergeAsync(new OwnerProof.StepUp(right, "s1"), FactRef.Parse(b), FactRef.Parse(a),
            ChangeContext.Owner, Ct);

        Assert.All(new[] { wrong, signedIn }, e => Assert.Equal(OwnerRule.StepUpRequired, e.Errors[0].Code));
        Assert.Equal("Confirm with your passkey to merge facts.", wrong.Errors[0].Message);
        Assert.Equal(a, kept.DisplayId);
    }

    [Fact]
    public async Task MemoryActions_FlipAndUnflip_PipeNotOwner_OwnerRefusalBeforeThePath()
    {
        var hub = await StartAsync(false);
        var nul = hub.MemoryDir + "\0x";

        var flip = await Assert.ThrowsAsync<RefusedException>(() =>
            hub.Grpc.Flip(new FlipRequest { Envelope = hub.Owner, Directory = nul }, Call()));
        var unflip = await Assert.ThrowsAsync<RefusedException>(() =>
            hub.Grpc.Unflip(new FlipRequest { Envelope = hub.Owner, Directory = nul }, Call()));

        Assert.StartsWith("only the owner flips a memory directory", flip.Message, StringComparison.Ordinal);
        Assert.StartsWith("only the owner unflips a memory directory", unflip.Message, StringComparison.Ordinal);
    }

    /// <summary>The same normalised words as a live fact are refused; <c>--force</c> adds them.</summary>
    [Fact]
    public async Task FactAdd_SameWords_RefusedNamingTheFact_ForceAdds()
    {
        var hub = await StartAsync();
        var first = await hub.Grpc.FactAdd(
            new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers short answers." }, Call());

        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            hub.Grpc.FactAdd(
                new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "prefers  SHORT answers" }, Call()));
        var forced =
            await hub.Grpc.FactAdd(
                new FactAddRequest
                { Envelope = hub.Owner, Type = "user", Text = "prefers  SHORT answers", Force = true }, Call());

        var id = first.Fact.DisplayId;
        Assert.Equal(
            $"duplicate of {id}: update it with aghub fact update {id} --rev {first.Fact.Revision}, or add with --force",
            refused.Message);
        Assert.StartsWith("no embedding model is configured", first.NearCheckNotRun, StringComparison.Ordinal);
        Assert.NotEqual(id, forced.Fact.DisplayId);
        Assert.Equal("", forced.NearCheckNotRun);
    }

    /// <summary>A near pair with no rare token telling them apart is refused; <c>force</c> adds it.</summary>
    [Fact]
    public async Task FactAdd_NearDuplicate_RefusedWithTheCosine_ForceAdds()
    {
        var hub = await StartAsync();
        var first = (await hub.Grpc.FactAdd(
            new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers short answers." }, Call())).Fact;
        var project =
            (await hub.Services.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single(p => p.Key == "DM");
        var actions = ActionsNear(hub, first);
        var fact = new NewFact(project.OrgId, project.Id, FactType.User, "Answers: prefers short.");

        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            actions.AddFactAsync(fact, false, false, null, ChangeContext.Owner, Ct));
        var forced = await actions.AddFactAsync(fact, true, false, null, ChangeContext.Owner, Ct);

        Assert.Equal(
            $"near-duplicate of {first.DisplayId} (cosine 0.97): update it with aghub fact update {first.DisplayId} --rev {first.Revision}, or add with --force",
            refused.Message);
        Assert.Equal(("Answers: prefers short.", null), (forced.Fact.Text, forced.NearCheckNotRun));
    }

    /// <summary>A replayed add has nobody to answer a near refusal: only the exact layer applies.</summary>
    [Fact]
    public async Task FactAdd_Replayed_NearHitAdded_ExactTwinRefused()
    {
        var hub = await StartAsync();
        var first = (await hub.Grpc.FactAdd(
            new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers short answers." }, Call())).Fact;
        var project =
            (await hub.Services.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single(p => p.Key == "DM");
        var actions = ActionsNear(hub, first);
        var near = new NewFact(project.OrgId, project.Id, FactType.User, "Answers: prefers short.");
        var twin = new NewFact(project.OrgId, project.Id, FactType.User, "prefers  SHORT answers");

        var added = await actions.AddFactAsync(near, false, true, null, ChangeContext.Owner, Ct);
        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            actions.AddFactAsync(twin, false, true, null, ChangeContext.Owner, Ct));

        Assert.Equal(("Answers: prefers short.", null), (added.Fact.Text, added.NearCheckNotRun));
        Assert.StartsWith($"duplicate of {first.DisplayId}:", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A replayed add does not run the near check at all.</summary>
    [Fact]
    public async Task FactAdd_QueuedLine_SkipsTheNearCheck()
    {
        var hub = await StartAsync();

        var live = await hub.Grpc.FactAdd(
            new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers short answers." }, Call());
        var queued = await hub.Grpc.FactAdd(
            new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers long answers." },
            new ReplayCallContext("FactAdd", Ct) { FromQueue = true });

        Assert.StartsWith("no embedding model is configured", live.NearCheckNotRun, StringComparison.Ordinal);
        Assert.Equal("", queued.NearCheckNotRun);
    }

    private static MemoryActions ActionsNear(Hub hub, FactInfo first)
    {
        return new MemoryActions(hub.Services.GetRequiredService<IUbtService>(),
            hub.Services.GetRequiredService<MemoryConfig>(),
            hub.Services.GetRequiredService<HubReader>(), hub.Services.GetRequiredService<ILogger<MemoryActions>>(),
            hub.Services.GetRequiredService<OwnerRule>(),
            hub.Services.GetRequiredService<IMemoryService>(), hub.Services.GetRequiredService<IMemoryDirectories>(),
            hub.Services.GetRequiredService<IMemoryImporter>(),
            hub.Services.GetRequiredService<IFactChecks>(), hub.Services.GetRequiredService<IBackFlow>(),
            hub.Services.GetRequiredService<TimeProvider>(), null,
            new NearDuplicates(hub.Services.GetRequiredService<IMemoryService>(), new OneVectorModel(),
                new OneHitIndex(FactRef.Parse(first.DisplayId).Id)));
    }

    /// <summary>A retired fact is not a duplicate.</summary>
    [Fact]
    public async Task FactAdd_SameWordsAsRetiredFact_Added()
    {
        var hub = await StartAsync();
        var first = (await hub.Grpc.FactAdd(
            new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers short answers." }, Call())).Fact;
        await hub.Grpc.FactRetire(new FactRetireRequest { Envelope = hub.Owner, Fact = first.DisplayId }, Call());

        var again = (await hub.Grpc.FactAdd(
            new FactAddRequest { Envelope = hub.Owner, Type = "user", Text = "Prefers short answers." }, Call())).Fact;

        Assert.NotEqual(first.DisplayId, again.DisplayId);
    }

    [Fact]
    public void MergeSubject_OrderFree_OlderFirst()
    {
        Assert.Equal("F-3+F-7", MemoryActions.MergeSubject(new FactRef(7), new FactRef(3)));
        Assert.Equal("F-3+F-7", MemoryActions.MergeSubject(new FactRef(3), new FactRef(7)));
    }

    private sealed class TestCaller : ICallerIdentity
    {
        public bool Owner { get; set; }

        public bool IsOwner(ServerCallContext call)
        {
            return Owner;
        }

        public bool IsOwnerUser(ServerCallContext call)
        {
            return true;
        }
    }

    private sealed class CountingDirectories(IMemoryDirectories inner) : IMemoryDirectories
    {
        public int Flips { get; private set; }

        public string? InProgress => inner.InProgress;

        public Task<IReadOnlyList<DirectoryView>> ListAsync(CancellationToken ct)
        {
            return inner.ListAsync(ct);
        }

        public Task<DirectoryRoundTrip> RoundTripAsync(string directory, CancellationToken ct)
        {
            return inner.RoundTripAsync(directory, ct);
        }

        public Task<DirectoryView> FlipAsync(string directory, ChangeContext ctx, CancellationToken ct,
            Action<FlipStep>? progress = null)
        {
            Flips++;
            return inner.FlipAsync(directory, ctx, ct, progress);
        }

        public Task<FlipReadiness> FlipReadinessAsync(string directory, CancellationToken ct)
        {
            return inner.FlipReadinessAsync(directory, ct);
        }

        public Task<FlipReadiness> UnflipReadinessAsync(string directory, CancellationToken ct)
        {
            return inner.UnflipReadinessAsync(directory, ct);
        }

        public Task<DirectoryView> UnflipAsync(string directory, ChangeContext ctx, CancellationToken ct)
        {
            Flips++;
            return inner.UnflipAsync(directory, ctx, ct);
        }

        public Task<WritePass> WriteAsync(string directory, ChangeContext ctx, CancellationToken ct)
        {
            return inner.WriteAsync(directory, ctx, ct);
        }

        public Task<IReadOnlyList<SkippedWrite>> WriteCardsAsync(IReadOnlyCollection<string> cards, ChangeContext ctx,
            CancellationToken ct)
        {
            return inner.WriteCardsAsync(cards, ctx, ct);
        }

        public Task<IReadOnlyList<ConflictView>> ConflictsAsync(string? directory, IReadOnlyCollection<long> orgs,
            CancellationToken ct)
        {
            return inner.ConflictsAsync(directory, orgs, ct);
        }
    }

    private sealed record Hub(string Root, string MemoryDir, ServiceProvider Services, TestCaller Caller)
    {
        public string Repo => Path.Combine(Root, "repo");

        public string DbPath => Path.Combine(Root, "data", "hub.db");

        public string Etiquette => Path.Combine(MemoryDir, "build-etiquette.md");

        public MemoryGrpcService Grpc => Services.GetRequiredService<MemoryGrpcService>();

        public MemoryActions Actions => Services.GetRequiredService<MemoryActions>();

        public Envelope Owner => new() { Agent = "owner", Session = "s-actions", Cwd = Repo };

        /// <summary>The same services with <paramref name="directories" /> in place of the hub's.</summary>
        public MemoryActions ActionsOver(IMemoryDirectories directories)
        {
            return new MemoryActions(Services.GetRequiredService<IUbtService>(),
                Services.GetRequiredService<MemoryConfig>(),
                Services.GetRequiredService<HubReader>(), Services.GetRequiredService<ILogger<MemoryActions>>(),
                Services.GetRequiredService<OwnerRule>(),
                Services.GetRequiredService<IMemoryService>(), directories,
                Services.GetRequiredService<IMemoryImporter>(), Services.GetRequiredService<IFactChecks>(),
                Services.GetRequiredService<IBackFlow>(), Services.GetRequiredService<TimeProvider>(),
                Services.GetService<IGraphService>());
        }
    }

    private sealed class OneVectorModel : IEmbeddingModel
    {
        public EmbeddingModelInfo Info { get; } = new("one-vector-1", 2, 512);

        public Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
            CancellationToken ct)
        {
            return Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>([
                .. texts.Select(_ => new ReadOnlyMemory<float>([1f, 0f]))
            ]);
        }
    }

    private sealed class OneHitIndex(long factId) : IVectorIndex
    {
        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct)
        {
            return SearchAsync(query, k, null, ct);
        }

        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k,
            IReadOnlyCollection<long>? orgIds,
            CancellationToken ct)
        {
            return Task.FromResult<IReadOnlyList<VectorHit>>([new VectorHit(factId, 0.97f)]);
        }

        public Task<int> CountAsync(CancellationToken ct)
        {
            return Task.FromResult(1);
        }

        public void Invalidate()
        {
        }
    }
}
