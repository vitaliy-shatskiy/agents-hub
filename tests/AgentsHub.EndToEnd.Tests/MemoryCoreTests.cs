using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Push;
using AgentsHub.Paths;
using AgentsHub.Scheduling;
using AgentsHub.Search;
using AgentsHub.Sessions;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Grpc.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The core's start, its <c>HubMemory</c> handlers and its configuration.</summary>
public sealed partial class MemoryCoreTests : MemoryCoreTestBase
{
    [Fact]
    public async Task Start_MigratesMemoryGraphScheduling_AndEnsuresBothFtsIndexes()
    {
        var s = await StartAsync();

        foreach (var history in new[] { "__ef_mem", "__ef_graph", "__ef_sched" })
            Assert.True(await ScalarAsync($"SELECT count(*) FROM {history}") > 0, history);
        foreach (var table in new[] { "mem_Fact", "mem_Card", "graph_Node", "graph_Edge", "sched_Job", "mem_FactFts" })
            Assert.Equal(1, await ScalarAsync($"SELECT count(*) FROM sqlite_master WHERE name = '{table}'"));

        // a later start recreates a derived trigger that went missing, and the fact index answers
        await using (var conn = HubDb.Open(new HubDbOptions { Path = DbPath }, false))
        {
            await using var drop = conn.CreateCommand();
            drop.CommandText = "DROP TRIGGER mem_fact_fts_ai";
            await drop.ExecuteNonQueryAsync(Ct);
        }

        await Migration(s).StartingAsync(Ct);
        Assert.Equal(1,
            await ScalarAsync(
                "SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'mem_fact_fts_ai'"));
        await Memory(s)
            .FactAdd(
                new FactAddRequest { Envelope = Owner, Type = "project", Text = "The hub listens on a named pipe." },
                Call());
        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM mem_FactFts WHERE mem_FactFts MATCH 'pipe'"));
    }

    [Fact]
    public async Task Registrations_ResolveEveryMemoryService_AndTheSwitchStartsTheScheduler_SeedingOnce()
    {
        var s = await StartAsync(extra: new Dictionary<string, string?>(StringComparer.Ordinal) { ["Memory:RescanMinutes"] = "20" });

        Assert.NotNull(s.GetRequiredService<MemoryGrpcService>());
        Assert.NotNull(s.GetRequiredService<QueueReplayer>());
        Assert.NotNull(s.GetRequiredService<IHybridSearch>());
        Assert.NotNull(s.GetRequiredService<IFactPush>());
        // with Scheduling:Enabled the host runs the scheduler: one hosted service, the last, that seeds and starts it
        var jobs = s.GetRequiredService<IHubJobs>();
        Assert.IsType<SchedulerService>(s.GetServices<IHostedService>().Last());
        Assert.Empty(await jobs.ListAsync(Ct));
        Assert.False(jobs.IsRunning);
        await Scheduler(s).StartAsync(Ct);
        Assert.True(jobs.IsRunning);
        var seeded = await jobs.ListAsync(Ct);
        // the defaults whose runners are compiled in, the weekly restore test and hook-perf report, the hourly claim release, and the memory rescan every Memory:RescanMinutes
        Assert.Equal(
            [
                ("atlas-refresh", "0 30 3 * * ?", true), ("claim-release", "0 15 * * * ?", true),
                ("hook-perf", "0 45 4 ? * SUN", true), ("index", "0 5 * * * ?", true), ("memory-rescan", "0 0/20 * * * ?", true),
                ("restore-test", "0 15 4 ? * SUN", true), ("run-checks", "0 35 * * * ?", true)
            ],
            seeded.Select(j => (j.Name, j.Cron, j.Enabled)));

        // a restart seeds again: no job twice, and a job the owner disabled stays disabled
        await Scheduler(s).StopAsync(Ct);
        Assert.False(jobs.IsRunning);
        await s.GetRequiredService<HubWriter>().WriteAsync(ChangeContext.Owner, async (w, ct) =>
        {
            await using var cmd = w.Connection.CreateCommand();
            cmd.Transaction = w.Transaction;
            cmd.CommandText = "UPDATE sched_Job SET Enabled = 0 WHERE Name = 'run-checks'";
            return await cmd.ExecuteNonQueryAsync(ct);
        }, Ct);
        await Scheduler(s).StartAsync(Ct);
        Assert.Equal(
        [
            ("atlas-refresh", true), ("claim-release", true), ("hook-perf", true), ("index", true),
            ("memory-rescan", true),
            ("restore-test", true), ("run-checks", false)
        ], (await jobs.ListAsync(Ct)).Select(j => (j.Name, j.Enabled)));
        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM sched_Job WHERE Name = 'memory-rescan'"));
    }

    [Fact]
    public async Task HubMemory_FactRoundTrip_InProcess()
    {
        var s = await StartAsync();
        var m = Memory(s);

        var added = (await m.FactAdd(
            new FactAddRequest
            {
                Envelope = Owner, Type = "feedback", Text = "Commit subjects describe the diff.",
                Why = "reviewers read the log"
            }, Call())).Fact;
        Assert.Equal(("F-1", "feedback", "Personal", "DM", "owner", 1L),
            (added.DisplayId, added.Type, added.Org, added.ProjectKey, added.SourceKind, added.Revision));
        Assert.Equal(added, (await m.FactShow(new FactShowRequest { Envelope = Owner, Fact = "f-1" }, Call())).Fact);

        var updated =
            (await m.FactUpdate(
                new FactUpdateRequest
                {
                    Envelope = Owner, Fact = "F-1", ExpectedRevision = added.Revision,
                    Text = "Commit subjects describe the change."
                }, Call())).Fact;
        Assert.Equal(("F-2", 1L, "Commit subjects describe the change.", "reviewers read the log"),
            (updated.DisplayId, updated.SupersedesId, updated.Text, updated.Why));
        var old = (await m.FactShow(new FactShowRequest { Envelope = Owner, Fact = "F-1" }, Call())).Fact;
        Assert.Equal(("superseded", true), (old.RetireReason, old.HasValidTo));

        var live = await m.FactList(new FactListRequest { Envelope = Owner, ProjectKey = "DM" }, Call());
        Assert.Equal(["F-2"], live.Facts.Select(f => f.DisplayId), StringComparer.Ordinal);
        var all = await m.FactList(new FactListRequest { Envelope = Owner, IncludeRetired = true, Limit = 1 }, Call());
        Assert.Equal(("F-1", 1), (Assert.Single(all.Facts).DisplayId, all.Remaining));

        await m.FactRetire(new FactRetireRequest { Envelope = Owner, Fact = "F-2", Reason = "no longer true" }, Call());
        Assert.Equal("no longer true",
            (await m.FactShow(new FactShowRequest { Envelope = Owner, Fact = "F-2" }, Call())).Fact.RetireReason);

        // as of a moment before it existed, the fact did not exist
        var before = await Assert.ThrowsAsync<NotFoundException>(() =>
            m.FactShow(new FactShowRequest { Envelope = Owner, Fact = "F-2", AsOf = 1 }, Call()));
        Assert.Contains("did not exist at 1970-01-01T00:00Z", before.Message);
    }

    [Fact]
    public async Task FactCalls_ModuleErrors_MapToStatusCodes()
    {
        var s = await StartAsync();
        var m = Memory(s);
        var added = (await m.FactAdd(
            new FactAddRequest { Envelope = Owner, Type = "user", Text = "Prefers short answers." }, Call())).Fact;
        await m.FactUpdate(
            new FactUpdateRequest { Envelope = Owner, Fact = "F-1", ExpectedRevision = added.Revision, Kind = "style" },
            Call());

        static async Task<StatusCode> CodeAsync<TRequest, TReply>(TRequest request,
            Func<TRequest, ServerCallContext, Task<TReply>> handler)
            where TRequest : class where TReply : class
        {
            return (await Assert.ThrowsAsync<RpcException>(() => Mapped(request, handler))).StatusCode;
        }

        Assert.Equal(StatusCode.Aborted,
            await CodeAsync(
                new FactUpdateRequest
                { Envelope = Owner, Fact = "F-1", ExpectedRevision = added.Revision, Kind = "tone" },
                m.FactUpdate));
        Assert.Equal(StatusCode.NotFound,
            await CodeAsync(new FactShowRequest { Envelope = Owner, Fact = "F-99" }, m.FactShow));
        Assert.Equal(StatusCode.FailedPrecondition,
            await CodeAsync(new FactShowRequest { Envelope = Owner, Fact = "311" }, m.FactShow));
        Assert.Equal(StatusCode.FailedPrecondition,
            await CodeAsync(new FactAddRequest { Envelope = Owner, Type = "opinion", Text = "x" }, m.FactAdd));
        Assert.Equal(StatusCode.FailedPrecondition,
            await CodeAsync(new FactAddRequest { Envelope = Owner, Type = "user", Text = "1\n2\n3\n4" }, m.FactAdd));
        Assert.Equal(StatusCode.FailedPrecondition,
            await CodeAsync(
                new FactAddRequest
                { Envelope = new Envelope { Cwd = Path.Combine(Root, "elsewhere") }, Type = "user", Text = "x" },
                m.FactAdd));
        Assert.Equal(StatusCode.FailedPrecondition,
            await CodeAsync(new FactUpdateRequest { Envelope = Owner, Fact = "F-1", ExpectedRevision = 2 }, m.FactUpdate));
        Assert.Equal(StatusCode.NotFound,
            await CodeAsync(new FactListRequest { Envelope = Owner, ProjectKey = "ZZ" }, m.FactList));
        Assert.Equal(StatusCode.FailedPrecondition,
            await CodeAsync(new NextTurnRequest { Envelope = new Envelope { Cwd = Repo } }, m.NextTurn));
    }

    [Fact]
    public async Task FactMerge_OwnerByIdentity_NeverByEnvelope_KeepsTheOlder()
    {
        var caller = new FixedCaller();
        var s = await StartAsync(caller);
        var m = Memory(s);
        foreach (var text in new[] { "Builds run with nice.", "Run builds with nice." })
            await m.FactAdd(new FactAddRequest { Envelope = Owner, Type = "feedback", Text = text }, Call());

        // the envelope says owner; the transport does not: refused
        var refused = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new FactMergeRequest { Envelope = Owner, Keep = "F-2", Drop = "F-1" }, m.FactMerge));
        Assert.Equal(StatusCode.FailedPrecondition, refused.StatusCode);
        Assert.Contains("only the owner merges facts", refused.Status.Detail);

        caller.Owner = true;
        var merged =
            await m.FactMerge(
                new FactMergeRequest
                { Envelope = new Envelope { Agent = "codex", Cwd = Repo }, Keep = "F-2", Drop = "F-1" }, Call());
        Assert.Equal("F-1", merged.Kept.DisplayId);
        var dropped = (await m.FactShow(new FactShowRequest { Envelope = Owner, Fact = "F-2" }, Call())).Fact;
        Assert.Equal((1L, "merged into F-1"), (dropped.MergedIntoId, dropped.RetireReason));
    }

    [Fact]
    public async Task QueuedFactAdd_ReplayedTwice_AppliesOnce()
    {
        var queue = Path.Combine(Root, "queue");
        Directory.CreateDirectory(queue);
        var s = await StartAsync(queueDir: queue);
        var envelope = Owner.Clone();
        var line = new QueuedWrite(Guid.CreateVersion7().ToString(), DateTimeOffset.UtcNow, "FactAdd", envelope,
                new FactAddRequest
                { Envelope = envelope, Type = "project", Text = "The hub replays the offline queue at start." },
                null)
            .Encode();
        var file = Path.Combine(queue, QueuedWrite.FileName(DateTimeOffset.UtcNow));
        var replayer = s.GetRequiredService<QueueReplayer>();

        await File.WriteAllBytesAsync(file, line, Ct);
        var first = await replayer.ReplayAsync(Ct);
        await File.WriteAllBytesAsync(file, line, Ct);
        var second = await replayer.ReplayAsync(Ct);

        Assert.Equal((1, 0, 0), (first.Applied, first.Duplicate, first.Rejected));
        Assert.Equal((0, 1, 0), (second.Applied, second.Duplicate, second.Rejected));
        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM mem_Fact"));
    }

    [Fact]
    public async Task MemoryImport_Verify_Report_OverTheConfiguredRoots()
    {
        var s = await StartAsync();
        var m = Memory(s);

        var dry = await m.MemoryImport(new MemoryImportRequest { Envelope = Owner, DryRun = true }, Call());
        Assert.Equal((true, 1, 1, 0L),
            (dry.DryRun, dry.Cards, dry.Facts, await ScalarAsync("SELECT count(*) FROM mem_Fact")));
        var import =
            await m.MemoryImport(
                new MemoryImportRequest { Envelope = Owner, Roots = { MemoryDir + Path.DirectorySeparatorChar } },
                Call());
        Assert.Equal((false, 1, 1, 1),
            (import.DryRun, import.Directories, import.Cards, import.CardsPerOrg["Personal"]));
        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM mem_Fact"));

        var verify = await m.MemoryVerify(new MemoryImportRequest { Envelope = Owner }, Call());
        Assert.Empty(verify.RoundTripFailures.Concat(verify.CoverageFailures).Concat(verify.Unreadable)
            .Concat(verify.GoneCards));
        var report = await m.MemoryReport(new MemoryReportRequest { Envelope = Owner }, Call());
        Assert.Equal((false, 0, true), (report.VectorsUsed, report.Similar.Count, report.Import.DryRun));

        var unknown = await Assert.ThrowsAsync<RefusedException>(() =>
            m.MemoryImport(new MemoryImportRequest { Envelope = Owner, Roots = { Path.Combine(Root, "other") } },
                Call()));
        Assert.Contains("is not a configured memory root", unknown.Message);

        // the imported card and fact are graph nodes an agent can link and walk
        var card = MemoryImporter.CardNode(RealPaths.Resolve(Path.Combine(MemoryDir, "build-etiquette.md"))).ToString();
        var link = await m.GraphLink(
            new GraphLinkRequest { Envelope = Owner, From = "fact:F-1", Kind = "relates", To = card }, Call());
        Assert.Equal(link.EdgeId,
            (await m.GraphLink(
                new GraphLinkRequest { Envelope = Owner, From = "fact:F-1", Kind = "relates", To = card }, Call()))
            .EdgeId);
        var shown = await m.GraphShow(new GraphShowRequest { Envelope = Owner, Node = "fact:F-1", Limit = 1 }, Call());
        Assert.Equal(card, Assert.Single(shown.Neighbors).Node);
        Assert.False(shown.Truncated);
    }

    [Fact]
    public async Task FindAll_TasksAndFacts_WithoutVectors_FactTitleCut()
    {
        var s = await StartAsync();
        var m = Memory(s);
        await s.GetRequiredService<IUbtService>()
            .CreateTaskAsync(new NewTask("DM", "Harden the pipe ACL"), ChangeContext.Owner, Ct);
        await m.FactAdd(
            new FactAddRequest
            {
                Envelope = Owner, Type = "project",
                Text = "The hub listens on a named pipe " + new string('x', 150) + "\nsecond line"
            }, Call());

        var found = await m.FindAll(new FindAllRequest { Envelope = Owner, Query = "pipe" }, Call());
        var tasksOnly = await m.FindAll(new FindAllRequest { Envelope = Owner, Query = "pipe", Kinds = { "task" } },
            Call());

        Assert.False(found.VectorsUsed);
        Assert.All(found.Hits, h => Assert.False(h.HasCosine)); // no vector scored them: absent, never 0
        Assert.Equal(["fact:F-1", "task:DM-1"],
            found.Hits.Select(h => $"{h.Kind}:{h.Id}").Order(StringComparer.Ordinal), StringComparer.Ordinal);
        var fact = found.Hits.Single(h => string.Equals(h.Kind, "fact", StringComparison.Ordinal));
        Assert.Equal(MemoryGrpcService.MaxTitle, fact.Title.Length);
        Assert.EndsWith("…", fact.Title);
        Assert.Equal(["task"], tasksOnly.Hits.Select(h => h.Kind), StringComparer.Ordinal);
        await Assert.ThrowsAsync<RefusedException>(() =>
            m.FindAll(new FindAllRequest { Envelope = Owner, Query = "pipe", Kinds = { "card" } }, Call()));
    }

    [Fact]
    public async Task Backup_AfterAMemoryImport_VerifiesClean()
    {
        // the copy's checks cover every table: the memory, graph and scheduling tables and the fact index included
        var s = await StartAsync(backupDir: Path.Combine(Root, "backup"));
        var m = Memory(s);
        await m.MemoryImport(new MemoryImportRequest { Envelope = Owner }, Call());
        await m.FactAdd(
            new FactAddRequest { Envelope = Owner, Type = "project", Text = "Backups verify the memory tables too." },
            Call());

        var copy = await s.GetRequiredService<BackupService>().RunAsync(Ct);

        Assert.True(copy.Verified, string.Join("; ", copy.Problems));
    }

    [Theory]
    [InlineData("short", "short")]
    [InlineData("first\nsecond", "first…")]
    public void FactTitle_IsTheFirstLine(string text, string title)
    {
        Assert.Equal(title, MemoryGrpcService.Title(text));
    }

    [Fact]
    public async Task Capsule_ShowsFactChanges()
    {
        var s = await StartAsync();
        await Memory(s)
            .FactAdd(
                new FactAddRequest { Envelope = Owner, Type = "project", Text = "The capsule lists fact changes." },
                Call());

        var capsule = await s.GetRequiredService<ISessionService>().PeekAsync(new CapsuleRequest(null, Repo, []), Ct);

        Assert.Contains("F-1,new fact", capsule.Text);
    }

    [Fact]
    public async Task NextTurn_Push_OverTheSession()
    {
        var s = await StartAsync();
        var m = Memory(s);

        Assert.Equal(1, (await m.NextTurn(new NextTurnRequest { Envelope = Owner }, Call())).Turn);
        Assert.Equal(2, (await m.NextTurn(new NextTurnRequest { Envelope = Owner }, Call())).Turn);
        var push = await m.Push(
            new PushRequest { Envelope = Owner, Paths = { Path.Combine(Repo, "nothing-links-here.cs") } }, Call());
        Assert.Equal(("", 0, false), (push.Text, push.FactIds.Count, push.Truncated));
    }

    [Fact]
    public async Task ACheckRootThatCannotBeResolved_FailsTheCheckCalls_NotTheStart()
    {
        // two links that point at each other: resolving the root fails with an IOException, as an unreadable root would
        var loop = Path.Combine(Root, "loop-a");
        File.CreateSymbolicLink(loop, Path.Combine(Root, "loop-b"));
        File.CreateSymbolicLink(Path.Combine(Root, "loop-b"), loop);
        var s = await StartAsync(checkRoot: loop);
        var m = Memory(s);

        await m.FactAdd(
            new FactAddRequest { Envelope = Owner, Type = "project", Text = "A fact without a check is added." },
            Call());
        // refused with the reason, as a check the hub cannot run: the caller sees it, and the queue sets such a line aside
        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            m.FactAdd(
                new FactAddRequest
                {
                    Envelope = Owner, Type = "project", Text = "With a check.", CheckId = "file-exists",
                    CheckArgs = "{}"
                }, Call()));
        Assert.Contains("a check root cannot be resolved", refused.Message);
        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM mem_Fact"));
    }

    [Fact]
    public void PipeCallerIdentity_WithoutAPipe_IsNotTheOwner()
    {
        Assert.False(new PipeCallerIdentity(null).IsOwner(Call()));
    }
}
