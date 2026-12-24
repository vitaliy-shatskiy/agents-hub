using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Scheduling;
using AgentsHub.Search;
using AgentsHub.Sessions;
using AgentsHub.Sessions.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>What the feature switches gate, and the backup, graph, offline queue and import batches of the memory.</summary>
public sealed class MemoryCoreWiringTests : MemoryCoreTestBase
{
    private static readonly string[] MemoryObjects =
        ["mem_", "graph_", "sched_", "atlas_", "__ef_mem", "__ef_graph", "__ef_sched", "__ef_atlas"];

    private async Task<IReadOnlyList<string>> SchemaAsync()
    {
        await using var conn = HubDb.Open(new HubDbOptions { Path = DbPath }, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT type || ' ' || name || ' ' || coalesce(sql, '') FROM sqlite_master ORDER BY type, name";
        var objects = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync(Ct);
        while (await r.ReadAsync(Ct))
            objects.Add(r.GetString(0));
        return objects;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var conn = HubDb.Open(new HubDbOptions { Path = DbPath }, false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    [Fact]
    public async Task Start_WithTheSwitchesOff_LeavesADatabaseWithoutMemoryUnchanged()
    {
        // a database of a hub without memory: storage, tasks, sessions and the task index
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        await HubDb.MigrateAsync(new HubDbOptions { Path = DbPath },
            [
                c => new UbtDbContext(new DbContextOptionsBuilder<UbtDbContext>().UseSqlite(c).Options),
                c => new SessionsDbContext(new DbContextOptionsBuilder<SessionsDbContext>().UseSqlite(c).Options)
            ],
            (c, ct) => FtsSchema.EnsureAsync(c, ct), async (c, ct) => [.. await FtsSchema.MissingAsync(c, ct)], Ct);
        var tasksOnly = await SchemaAsync();
        Assert.NotEmpty(tasksOnly);

        var s = await StartWithDefaultsAsync();

        // every start migrates the site's tables whatever the switches say: exactly those are added
        var after = await SchemaAsync();
        Assert.Empty(tasksOnly.Except(after));
        var added = after.Except(tasksOnly).Select(o => o.Split(' ')).ToList();
        Assert.Equal(
            [
                "__ef_site", "site_EnrollToken", "site_Passkey", "site_SigninLink", "site_SigninLinkSecret",
                "site_User", "site_UserStamp"
            ],
            added.Where(o => o[0] == "table").Select(o => o[1]).Order(StringComparer.Ordinal));
        Assert.All(added,
            o => Assert.Matches("^(IX_site_|sqlite_autoindex_site_|sqlite_autoindex___ef_site|site_|__ef_site)", o[1]));
        Assert.DoesNotContain(await SchemaAsync(),
            o => MemoryObjects.Any(p => o.Split(' ')[1].StartsWith(p, StringComparison.Ordinal)));
        // no memory module is built, no job registry exists, nothing of it is hosted
        Assert.Equal(HubFeatures.None, s.GetRequiredService<HubFeatures>());
        Assert.Null(s.GetService<IMemoryService>());
        Assert.Null(s.GetService<IGraphService>());
        Assert.Null(s.GetService<IMemoryImporter>());
        Assert.Null(s.GetService<IHybridSearch>());
        Assert.Null(s.GetService<IHubJobs>());
        Assert.DoesNotContain(s.GetServices<IHostedService>(), h => h is SchedulerService);
        Assert.All(s.GetServices<IHostedService>(),
            h => Assert.StartsWith("AgentsHub.Core", h.GetType().Namespace!, StringComparison.Ordinal));

        // tasks work as before, and their writes change no schema either
        var ubt = s.GetRequiredService<IUbtService>();
        await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "DM", "Demo", Repo),
            ChangeContext.Owner, Ct);
        Assert.Equal("DM-1",
            (await ubt.CreateTaskAsync(new NewTask("DM", "Harden the pipe ACL"), ChangeContext.Owner, Ct)).DisplayId);
        var capsule = await s.GetRequiredService<ISessionService>().PeekAsync(new CapsuleRequest(null, Repo, []), Ct);
        Assert.Contains("DM-1", capsule.Text);
        Assert.Equal(after, await SchemaAsync());
    }

    [Fact]
    public async Task SwitchesOff_EveryHubMemoryRpc_AnswersNotEnabled_AndWritesNothing()
    {
        var s = await StartWithDefaultsAsync();
        var m = Memory(s);
        var before = await SchemaAsync();
        var e = Owner;
        (string Rpc, string Feature, Func<Task> Call)[] calls =
        [
            ("FactAdd", "memory",
                () => m.FactAdd(new FactAddRequest { Envelope = e, Type = "user", Text = "x" }, Call())),
            ("FactUpdate", "memory",
                () => m.FactUpdate(new FactUpdateRequest { Envelope = e, Fact = "F-1", Kind = "style" }, Call())),
            ("FactRetire", "memory", () => m.FactRetire(new FactRetireRequest { Envelope = e, Fact = "F-1" }, Call())),
            ("FactShow", "memory", () => m.FactShow(new FactShowRequest { Envelope = e, Fact = "F-1" }, Call())),
            ("FactList", "memory", () => m.FactList(new FactListRequest { Envelope = e }, Call())),
            ("MemoryImport", "memory", () => m.MemoryImport(new MemoryImportRequest { Envelope = e }, Call())),
            ("MemoryVerify", "memory", () => m.MemoryVerify(new MemoryImportRequest { Envelope = e }, Call())),
            ("MemoryReport", "memory", () => m.MemoryReport(new MemoryReportRequest { Envelope = e }, Call())),
            ("FactMerge", "memory",
                () => m.FactMerge(new FactMergeRequest { Envelope = e, Keep = "F-1", Drop = "F-2" }, Call())),
            ("RoundTrip", "memory", () => m.RoundTrip(new RoundTripRequest { Envelope = e }, Call())),
            ("Flip", "memory", () => m.Flip(new FlipRequest { Envelope = e, Directory = "x" }, Call())),
            ("Unflip", "memory", () => m.Unflip(new FlipRequest { Envelope = e, Directory = "x" }, Call())),
            ("FlipState", "memory", () => m.FlipState(new FlipRequest { Envelope = e }, Call())),
            ("FileChanged", "memory",
                () => m.FileChanged(new FileChangedRequest { Envelope = e, Path = "x.md" }, Call())),
            ("MemoryConflicts", "memory", () => m.MemoryConflicts(new MemoryConflictsRequest { Envelope = e }, Call())),
            ("NextTurn", "memory", () => m.NextTurn(new NextTurnRequest { Envelope = e }, Call())),
            ("Push", "memory", () => m.Push(new PushRequest { Envelope = e }, Call())),
            ("PushAck", "memory", () => m.PushAck(new PushAckRequest { Envelope = e, PushId = 1 }, Call())),
            ("GraphLink", "graph",
                () => m.GraphLink(
                    new GraphLinkRequest { Envelope = e, From = "task:DM-1", Kind = "relates", To = "task:DM-2" },
                    Call())),
            ("GraphShow", "graph",
                () => m.GraphShow(new GraphShowRequest { Envelope = e, Node = "task:DM-1" }, Call())),
            ("FindAll", "search", () => m.FindAll(new FindAllRequest { Envelope = e, Query = "pipe" }, Call()))
        ];

        foreach (var (rpc, feature, call) in calls)
        {
            var off = await Assert.ThrowsAsync<RpcException>(call);
            Assert.True(off.StatusCode == StatusCode.Unimplemented, rpc);
            Assert.StartsWith($"{feature} is not enabled on this hub", off.Status.Detail, StringComparison.Ordinal);
        }

        Assert.Equal(before, await SchemaAsync());
    }

    [Fact]
    public async Task SwitchesOff_AQueuedFactWrite_IsSetAside_TheTaskWriteBehindItReplays()
    {
        var queue = Path.Combine(Root, "queue");
        Directory.CreateDirectory(queue);
        var s = await StartWithDefaultsAsync(queue);
        await s.GetRequiredService<IUbtService>().AddProjectAsync(
            new NewProject("Personal", DataClass.Personal, "DM", "Demo", Repo), ChangeContext.Owner, Ct);
        var now = DateTimeOffset.UtcNow;
        await File.WriteAllBytesAsync(Path.Combine(queue, QueuedWrite.FileName(now)),
        [
            .. Line(now, "FactAdd", new FactAddRequest { Type = "project", Text = "Queued while the hub was down." }),
            .. Line(now, "Add", new AddRequest { Title = "a task queued behind the fact" })
        ], Ct);

        var report = await s.GetRequiredService<QueueReplayer>().ReplayAsync(Ct);

        Assert.Equal((1, 0, 1, 1), (report.Applied, report.Duplicate, report.Rejected, report.FilesDeleted));
        var rejected = await File.ReadAllTextAsync(Directory.GetFiles(queue, "*.rejected.jsonl").Single(), Ct);
        Assert.Contains("memory is not enabled on this hub", rejected);
        Assert.Contains("Queued while the hub was down.", rejected);
        Assert.Equal("a task queued behind the fact",
            Assert.Single(await s.GetRequiredService<IUbtService>().ListAsync(new TaskQuery("DM", null, null, 10), Ct))
                .Title);
    }

    [Theory]
    [InlineData("Memory:Enabled", "Memory:Enabled needs Graph:Enabled")]
    [InlineData("Search:Enabled", "Search:Enabled needs Memory:Enabled")]
    [InlineData("Scheduling:Enabled", "Scheduling:Enabled needs Memory:Enabled")]
    public void ASwitchWithoutTheOneItNeeds_RefusesTheStart(string key, string message)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [key] = "true" }).Build();

        Assert.Contains(message, Assert.Throws<InvalidOperationException>(() => HubFeatures.From(config)).Message);
        Assert.Contains("is not true or false", Assert.Throws<InvalidOperationException>(() => HubFeatures.From(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = "yes" })
                .Build())).Message);
    }

    [Fact]
    public async Task GraphAlone_ServesTheGraph_TheMemoryStaysOff()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Hub:DataPath"] = DbPath, ["Graph:Enabled"] = "true" }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        Program.AddHubServices(services, config);
        Provider = services.BuildServiceProvider();
        await Migration(Provider).StartingAsync(Ct);
        var m = Memory(Provider);

        var schema = await SchemaAsync();
        Assert.Contains(schema, o => o.StartsWith("table graph_Node ", StringComparison.Ordinal));
        Assert.DoesNotContain(schema,
            o => o.Split(' ')[1].StartsWith("mem_", StringComparison.Ordinal) ||
                 o.Split(' ')[1].StartsWith("sched_", StringComparison.Ordinal));
        // the graph answers (it holds no such node yet); the memory does not
        var none = await Assert.ThrowsAsync<NotFoundException>(() =>
            m.GraphShow(new GraphShowRequest { Envelope = Owner, Node = "task:DM-1" }, Call()));
        Assert.Contains("node task:DM-1 does not exist", none.Message);
        var off = await Assert.ThrowsAsync<RpcException>(() =>
            m.FactList(new FactListRequest { Envelope = Owner }, Call()));
        Assert.StartsWith("memory is not enabled on this hub", off.Status.Detail, StringComparison.Ordinal);
    }

    private byte[] Line(DateTimeOffset at, string rpc, IMessage request)
    {
        var envelope = Owner.Clone();
        request.Descriptor.FindFieldByName("envelope").Accessor.SetValue(request, envelope);
        return new QueuedWrite(Guid.CreateVersion7().ToString(), at, rpc, envelope, request, null).Encode();
    }

    [Fact]
    public async Task QueuedFactWrite_WhoseCheckRootCannotBeResolved_IsSetAsideWithItsReason_TheRestReplays()
    {
        var queue = Path.Combine(Root, "queue");
        Directory.CreateDirectory(queue);
        // two links that point at each other: resolving the root fails with an IOException, as an unreadable root would
        var loop = Path.Combine(Root, "loop-a");
        try
        {
            File.CreateSymbolicLink(loop, Path.Combine(Root, "loop-b"));
            File.CreateSymbolicLink(Path.Combine(Root, "loop-b"), loop);
        }
        catch (IOException ex)
        {
            Assert.Skip($"this process may not create symbolic links: {ex.Message}");
        }

        var s = await StartAsync(queueDir: queue, checkRoot: loop);
        var now = DateTimeOffset.UtcNow;
        await File.WriteAllBytesAsync(Path.Combine(queue, QueuedWrite.FileName(now)),
        [
            .. Line(now, "FactAdd",
                new FactAddRequest
                    { Type = "project", Text = "With a check.", CheckId = "file-exists", CheckArgs = "{}" }),
            .. Line(now, "FactAdd", new FactAddRequest { Type = "project", Text = "A plain fact queued behind it." }),
            .. Line(now, "Add", new AddRequest { Title = "a task queued behind both" })
        ], Ct);

        var report = await s.GetRequiredService<QueueReplayer>().ReplayAsync(Ct);

        Assert.Equal((2, 0, 1, 1), (report.Applied, report.Duplicate, report.Rejected, report.FilesDeleted));
        var rejected = await File.ReadAllTextAsync(Directory.GetFiles(queue, "*.rejected.jsonl").Single(), Ct);
        Assert.Contains("With a check.", rejected);
        Assert.Contains("check root", rejected);
        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM mem_Fact"));
        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM ubt_Task"));
        Assert.False(s.GetRequiredService<QueueReplayer>().HasWork());
    }

    [Fact]
    public async Task Backup_AMemoryRowTheLogDoesNotExplain_IsNotVerified()
    {
        var s = await StartAsync(backupDir: Path.Combine(Root, "backup"));
        await Memory(s)
            .FactAdd(
                new FactAddRequest
                { Envelope = Owner, Type = "project", Text = "Backups check the fact rows against the log." },
                Call());
        Assert.True((await s.GetRequiredService<BackupService>().RunAsync(Ct)).Verified);
        await ExecuteAsync("UPDATE mem_Fact SET Why = 'changed behind the log'");

        var copy = await s.GetRequiredService<BackupService>().RunAsync(Ct);

        Assert.False(copy.Verified);
        Assert.Contains(copy.Problems, p => p.StartsWith("log: fact #1", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("mem_PushedFact")]
    [InlineData("graph_Edge")]
    [InlineData("sched_Job")]
    public async Task Backup_OfADatabaseThatLostAModuleTable_IsNotVerified(string table)
    {
        var s = await StartAsync(backupDir: Path.Combine(Root, "backup"));
        // the table is gone from the source too, so the copy's row counts agree with it
        await ExecuteAsync(table switch
        {
            "mem_PushedFact" => "DROP TABLE mem_PushedFact",
            "graph_Edge" => "DROP TABLE graph_Edge",
            _ => "DROP TABLE sched_Job"
        });

        var copy = await s.GetRequiredService<BackupService>().RunAsync(Ct);

        Assert.False(copy.Verified);
        Assert.Contains($"{table}: no such table in the copy", copy.Problems);
    }

    [Fact]
    public async Task FactAdd_ThroughTheHub_IsAGraphNode_Linkable_WithItsCitations()
    {
        var s = await StartAsync();
        var m = Memory(s);
        await s.GetRequiredService<IUbtService>()
            .CreateTaskAsync(new NewTask("DM", "Harden the pipe ACL"), ChangeContext.Owner, Ct);
        var cited = Path.Combine(Repo, "docs", "pipe.md");

        await m.FactAdd(
            new FactAddRequest
            {
                Envelope = Owner, Type = "project", Text = $"The pipe ACL is described in {cited} and tracked in DM-1."
            }, Call());
        await m.FactAdd(
            new FactAddRequest
            { Envelope = Owner, Type = "project", Text = "The pipe name comes from the machine config." }, Call());

        // both facts are nodes at once: an agent links them without an import in between
        var link = await m.GraphLink(
            new GraphLinkRequest { Envelope = Owner, From = "fact:F-1", Kind = "relates", To = "fact:F-2" }, Call());
        Assert.Equal(link.EdgeId,
            (await m.GraphLink(
                new GraphLinkRequest
                { Envelope = Owner, From = "fact:F-1", Kind = "relates", To = "fact:F-2" }, Call())).EdgeId);
        // and the fact cites what its text names, as an imported fact does
        var cites = await m.GraphShow(
            new GraphShowRequest { Envelope = Owner, Node = "fact:F-1", EdgeKinds = { "cites" } }, Call());
        Assert.Contains("task:DM-1", cites.Neighbors.Select(n => n.Node));
        Assert.Contains(cites.Neighbors,
            n => n.Node.StartsWith("file:", StringComparison.Ordinal) &&
                 n.Node.EndsWith("/docs/pipe.md", StringComparison.OrdinalIgnoreCase));
        Assert.All(cites.Neighbors, n => Assert.StartsWith("parser:fact-", n.Origin, StringComparison.Ordinal));

        // a new wording is a new fact: it is a node with its own citations, and the old one's end
        var reworded =
            (await m.FactUpdate(
                new FactUpdateRequest
                {
                    Envelope = Owner, Fact = "F-1", ExpectedRevision = 1, Text = "The pipe ACL work is tracked in DM-1."
                }, Call())).Fact;
        Assert.Equal("F-3", reworded.DisplayId);
        Assert.Equal(["task:DM-1"],
            (await m.GraphShow(new GraphShowRequest { Envelope = Owner, Node = "fact:F-3", EdgeKinds = { "cites" } },
                Call())).Neighbors.Select(n => n.Node));
        Assert.Empty(
            (await m.GraphShow(new GraphShowRequest { Envelope = Owner, Node = "fact:F-1", EdgeKinds = { "cites" } },
                Call())).Neighbors);
        await m.FactRetire(new FactRetireRequest { Envelope = Owner, Fact = "F-3" }, Call());
        Assert.Empty(
            (await m.GraphShow(new GraphShowRequest { Envelope = Owner, Node = "fact:F-3", EdgeKinds = { "cites" } },
                Call())).Neighbors);
    }

    [Fact]
    public async Task GraphLink_OfAFactThatHasNoNodeYet_WritesItFirst()
    {
        var s = await StartAsync();
        var m = Memory(s);
        var project = (await s.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single(p => p.Key == "DM");
        // a fact the store holds and the graph does not
        await s.GetRequiredService<IMemoryService>().AddFactAsync(
            new NewFact(project.OrgId, project.Id, FactType.Project, "Stored without a node."),
            ChangeContext.Owner, Ct);
        await s.GetRequiredService<IUbtService>()
            .CreateTaskAsync(new NewTask("DM", "Harden the pipe ACL"), ChangeContext.Owner, Ct);
        Assert.Null(await s.GetRequiredService<IGraphService>().NodeAsync(new NodeRef("fact", "F-1"), Ct));

        var unknown = await Assert.ThrowsAsync<NotFoundException>(() =>
            m.GraphLink(new GraphLinkRequest { Envelope = Owner, From = "fact:F-9", Kind = "relates", To = "fact:F-1" },
                Call()));
        Assert.Contains("F-9", unknown.Message);
        await m.FactAdd(new FactAddRequest { Envelope = Owner, Type = "project", Text = "Added through the hub." },
            Call());
        var link = await m.GraphLink(
            new GraphLinkRequest { Envelope = Owner, From = "fact:F-2", Kind = "references", To = "fact:F-1" }, Call());

        Assert.True(link.EdgeId > 0);
        Assert.Equal(["fact:F-1"],
            (await m.GraphShow(
                new GraphShowRequest { Envelope = Owner, Node = "fact:F-2", EdgeKinds = { "references" } }, Call()))
            .Neighbors.Select(n => n.Node));
    }

    [Fact]
    public async Task MemoryImport_RunsInBoundedBatches_OtherWritesLandBetweenThem_ProgressIsTold()
    {
        var s = await StartAsync();
        var more = MemoryImporter.BatchCards * 2 + 3;
        for (var i = 0; i < more; i++)
            await File.WriteAllTextAsync(Path.Combine(MemoryDir, $"shelf-{i:00}.md"),
                $"---\nname: shelf-{i:00}\ndescription: Shelf {i}\nmetadata:\n  type: reference\n---\n\nThe kettle on shelf {i} is descaled monthly.\n",
                Ct);
        var total = more + 1;
        var ubt = s.GetRequiredService<IUbtService>();
        var seen = new List<(MemoryImportProgress Progress, long CardsInHub, string Task)>();
        var options = new MemoryImportOptions(s.GetRequiredService<MemoryConfig>().Roots, false)
        {
            Configured = s.GetRequiredService<MemoryConfig>().Roots,
            Progress = async (p, c) =>
            {
                // another write lands while the import is under way, and what the batch wrote is committed by now
                var task = await ubt.CreateTaskAsync(new NewTask("DM", $"written after {p.CardsDone} card files"),
                    ChangeContext.Owner, c);
                seen.Add((p, await ScalarAsync("SELECT count(*) FROM mem_Card"), task.DisplayId));
            }
        };

        var report = await s.GetRequiredService<IMemoryImporter>().ImportAsync(options, ChangeContext.Owner, Ct);

        Assert.Equal(total, report.Cards);
        Assert.Equal([MemoryImporter.BatchCards, MemoryImporter.BatchCards * 2, total, total],
            seen.Select(x => x.Progress.CardsDone));
        Assert.Equal([MemoryImporter.BatchCards, MemoryImporter.BatchCards * 2, total, total],
            seen.Select(x => x.CardsInHub));
        Assert.Equal([false, false, false, true], seen.Select(x => x.Progress.RootDone));
        Assert.Equal(["DM-1", "DM-2", "DM-3", "DM-4"], seen.Select(x => x.Task));
        Assert.All(seen,
            x => Assert.Equal((MemoryDir, 1, 1, total),
                (x.Progress.Root, x.Progress.RootNumber, x.Progress.Roots, x.Progress.Cards)));

        // over the rpc the reply says how many batches there were; a second run over unchanged files writes nothing and still runs in them
        var again = await Memory(s).MemoryImport(new MemoryImportRequest { Envelope = Owner }, Call());
        Assert.Equal((4, total), (again.Batches, again.Cards));
        Assert.Equal(0,
            (await Memory(s).MemoryImport(new MemoryImportRequest { Envelope = Owner, DryRun = true }, Call()))
            .Batches);
    }

    /// <summary>The source history's scratch is a folder of the hub's own in its data folder.</summary>
    [Fact]
    public async Task MemoryHub_HasTheSourceHistory()
    {
        var s = await StartAsync();

        Assert.IsType<SourceHistory>(s.GetService<ISourceHistory>());
        Assert.Equal(Path.Combine(Path.GetDirectoryName(DbPath)!, "git-scratch"),
            s.GetRequiredService<GitOptions>().ScratchRoot);
    }
}
