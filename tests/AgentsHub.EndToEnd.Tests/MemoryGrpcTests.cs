using System.Globalization;
using System.Security.Principal;
using AgentsHub.Storage;
using Grpc.Core;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     <c>HubMemory</c> over the named pipe; skipped without one. <see cref="MemoryCoreTests" /> covers the handlers in
///     process everywhere.
/// </summary>
public class MemoryGrpcTests
{
    private const string NeedsThePipe = "the hub is hosted on a Windows named pipe: this runs on Windows";

    private static Envelope Owner => TestHub.Owner;

    private static HubMemory.HubMemoryClient Client(TestHub hub)
    {
        return new HubMemory.HubMemoryClient(TestHub.Channel(hub.PipeName));
    }

    [Fact]
    public async Task HubMemory_FactRoundTripOverPipe()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        await using var hub = await TestHub.StartAsync(args: TestHub.AllFeatures);
        var ct = TestContext.Current.CancellationToken;
        await hub.SeedAsync();
        var memory = Client(hub);

        var added = (await memory.FactAddAsync(
            new FactAddRequest { Envelope = Owner, Type = "feedback", Text = "Commit subjects describe the diff." },
            cancellationToken: ct)).Fact;
        Assert.Equal(("F-1", "DM", "Personal"), (added.DisplayId, added.ProjectKey, added.Org));
        Assert.Equal(added,
            (await memory.FactShowAsync(new FactShowRequest { Envelope = Owner, Fact = "F-1" }, cancellationToken: ct))
            .Fact);
        var updated = (await memory.FactUpdateAsync(
            new FactUpdateRequest
            {
                Envelope = Owner, Fact = "F-1", ExpectedRevision = added.Revision, Text = "Subjects describe the diff."
            },
            cancellationToken: ct)).Fact;
        Assert.Equal(("F-2", 1L), (updated.DisplayId, updated.SupersedesId));
        Assert.Equal(["F-2"],
            (await memory.FactListAsync(new FactListRequest { Envelope = Owner }, cancellationToken: ct)).Facts
            .Select(f => f.DisplayId));
        await memory.FactRetireAsync(new FactRetireRequest { Envelope = Owner, Fact = "F-2", Reason = "done" },
            cancellationToken: ct);
        Assert.Empty(
            (await memory.FactListAsync(new FactListRequest { Envelope = Owner }, cancellationToken: ct)).Facts);

        var found = await memory.FindAllAsync(
            new FindAllRequest { Envelope = Owner, Query = "diff", AllProjects = true }, cancellationToken: ct);
        Assert.False(found.VectorsUsed);
        // the capsule over the pipe carries the fact rows
        var capsule = await hub.Client.CapsuleAsync(new PeekCapsuleRequest { Envelope = Owner }, cancellationToken: ct);
        Assert.Contains("F-2,fact retired", capsule.Text);
    }

    [Fact]
    public async Task MigratesMemoryGraphSchedulingAtStart()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        await using var hub = TestHub.Create(TestHub.AllFeatures);
        Assert.False(File.Exists(hub.Db.Path));

        await hub.StartCoreAsync();

        await using var conn = HubDb.Open(hub.Db, true);
        foreach (var history in new[] { "__ef_mem", "__ef_graph", "__ef_sched" })
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT count(*) FROM {history}";
            Assert.True(
                Convert.ToInt64(await cmd.ExecuteScalarAsync(TestContext.Current.CancellationToken),
                    CultureInfo.InvariantCulture) > 0, history);
        }

        await using var fts = conn.CreateCommand();
        fts.CommandText =
            "SELECT count(*) FROM sqlite_master WHERE name IN ('mem_FactFts', 'mem_fact_fts_ai', 'mem_fact_fts_ad', 'mem_fact_fts_au')";
        Assert.Equal(4L, await fts.ExecuteScalarAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Errors_MapToStatusCodes_ForFactCalls()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        await using var hub = await TestHub.StartAsync(args: TestHub.AllFeatures);
        var ct = TestContext.Current.CancellationToken;
        await hub.SeedAsync();
        var memory = Client(hub);
        var added = (await memory.FactAddAsync(
            new FactAddRequest { Envelope = Owner, Type = "user", Text = "Prefers short answers." },
            cancellationToken: ct)).Fact;
        await memory.FactAddAsync(
            new FactAddRequest { Envelope = Owner, Type = "user", Text = "Prefers brief answers." },
            cancellationToken: ct);
        await memory.FactUpdateAsync(
            new FactUpdateRequest { Envelope = Owner, Fact = "F-1", ExpectedRevision = added.Revision, Kind = "style" },
            cancellationToken: ct);

        await AssertStatus(StatusCode.NotFound,
            memory.FactShowAsync(new FactShowRequest { Envelope = Owner, Fact = "F-99" }, cancellationToken: ct));
        var stale = await AssertStatus(StatusCode.Aborted,
            memory.FactUpdateAsync(
                new FactUpdateRequest
                { Envelope = Owner, Fact = "F-1", ExpectedRevision = added.Revision, Kind = "tone" },
                cancellationToken: ct));
        Assert.Contains("changed by another write", stale.Status.Detail);
        await AssertStatus(StatusCode.FailedPrecondition,
            memory.FactAddAsync(new FactAddRequest { Envelope = Owner, Type = "user", Text = "1\n2\n3\n4" },
                cancellationToken: ct));
        await AssertStatus(StatusCode.FailedPrecondition,
            memory.MemoryImportAsync(new MemoryImportRequest { Envelope = Owner, DryRun = true },
                cancellationToken: ct));
        // the flip is the owner's: refused without elevation; with it, the unknown directory is named
        var flip = Elevated()
            ? await AssertStatus(StatusCode.NotFound,
                memory.FlipAsync(new FlipRequest { Envelope = Owner, Directory = @"C:\mem" }, cancellationToken: ct))
            : await AssertStatus(StatusCode.FailedPrecondition,
                memory.FlipAsync(new FlipRequest { Envelope = Owner, Directory = @"C:\mem" }, cancellationToken: ct));
        Assert.Contains(Elevated() ? "is not in the hub" : "only the owner flips", flip.Status.Detail);

        // the envelope says owner, the process is not elevated: refused
        if (!Elevated())
        {
            var merge = await AssertStatus(StatusCode.FailedPrecondition,
                memory.FactMergeAsync(new FactMergeRequest { Envelope = Owner, Keep = "F-1", Drop = "F-2" },
                    cancellationToken: ct));
            Assert.Contains("only the owner merges facts", merge.Status.Detail);
        }
        else
        {
            // an elevated test process of the hub's own user is the owner in development mode
            Assert.Equal("F-1",
                (await memory.FactMergeAsync(new FactMergeRequest { Envelope = Owner, Keep = "F-2", Drop = "F-1" },
                    cancellationToken: ct)).Kept.DisplayId);
        }
    }

    [Fact]
    public async Task SwitchesOff_OverThePipe_HubMemoryAnswersNotEnabled_AndTheHubHasNoMemory()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        // the defaults: no switch in the machine config
        await using var hub = await TestHub.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        await hub.SeedAsync();
        var memory = Client(hub);

        var facts = await AssertStatus(StatusCode.Unimplemented,
            memory.FactListAsync(new FactListRequest { Envelope = Owner }, cancellationToken: ct));
        Assert.StartsWith("memory is not enabled on this hub", facts.Status.Detail, StringComparison.Ordinal);
        var graph = await AssertStatus(StatusCode.Unimplemented,
            memory.GraphShowAsync(new GraphShowRequest { Envelope = Owner, Node = "task:DM-1" },
                cancellationToken: ct));
        Assert.StartsWith("graph is not enabled on this hub", graph.Status.Detail, StringComparison.Ordinal);
        var find = await AssertStatus(StatusCode.Unimplemented,
            memory.FindAllAsync(new FindAllRequest { Envelope = Owner, Query = "pipe" }, cancellationToken: ct));
        Assert.StartsWith("search is not enabled on this hub", find.Status.Detail, StringComparison.Ordinal);

        // the tasks, their search and the capsule are what they were, and the database holds no memory object
        await hub.Client.AddAsync(new AddRequest { Envelope = Owner, Title = "Harden the pipe ACL" },
            cancellationToken: ct);
        Assert.Equal(["DM-1"],
            (await hub.Client.FindAsync(new FindRequest { Envelope = Owner, Query = "pipe" }, cancellationToken: ct))
            .Hits.Select(h => h.DisplayId));
        Assert.Contains("DM-1",
            (await hub.Client.CapsuleAsync(new PeekCapsuleRequest { Envelope = Owner }, cancellationToken: ct)).Text);
        await using var conn = HubDb.Open(hub.Db, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT count(*) FROM sqlite_master WHERE name LIKE 'mem\\_%' ESCAPE '\\' OR name LIKE 'graph\\_%' ESCAPE '\\' OR name LIKE 'sched\\_%' ESCAPE '\\' OR name LIKE 'atlas\\_%' ESCAPE '\\' "
            + "OR name IN ('__ef_mem', '__ef_graph', '__ef_sched', '__ef_atlas')";
        Assert.Equal(0L, await cmd.ExecuteScalarAsync(ct));
    }

    [Fact]
    public async Task Restore_AHubWithTheMemoryOn_StartsOnABackupCopy_FactsAndLinksReadable_WritesWork()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("aghub-restore-").FullName;
        try
        {
            string copy;
            await using (var hub = await TestHub.StartAsync(Path.Combine(root, "backup"), args: TestHub.AllFeatures))
            {
                await hub.SeedAsync();
                var memory = Client(hub);
                await hub.Client.AddAsync(new AddRequest { Envelope = Owner, Title = "Harden the pipe ACL" },
                    cancellationToken: ct);
                await memory.FactAddAsync(
                    new FactAddRequest
                    { Envelope = Owner, Type = "project", Text = "The pipe ACL work is tracked in DM-1." },
                    cancellationToken: ct);
                await memory.FactAddAsync(
                    new FactAddRequest
                    { Envelope = Owner, Type = "project", Text = "The pipe name comes from the machine config." },
                    cancellationToken: ct);
                await memory.GraphLinkAsync(
                    new GraphLinkRequest { Envelope = Owner, From = "fact:F-1", Kind = "relates", To = "fact:F-2" },
                    cancellationToken: ct);

                var reply = await hub.Client.BackupAsync(new BackupRequest { Envelope = Owner, RunNow = true },
                    cancellationToken: ct);

                // the copy's checks covered the memory, graph and scheduling tables and the log of every logged one
                Assert.True(reply.LastVerified, string.Join("; ", reply.Problems));
                copy = reply.LastPath;
                await memory.FactAddAsync(
                    new FactAddRequest { Envelope = Owner, Type = "project", Text = "Written after the copy." },
                    cancellationToken: ct);
            }

            var restored = Path.Combine(root, "restored", "hub.db");
            Directory.CreateDirectory(Path.GetDirectoryName(restored)!);
            File.Copy(copy, restored);
            await using var again = await TestHub.StartAsync(Path.Combine(root, "backup-2"), restored, TestHub.AllFeatures);
            var read = Client(again);

            Assert.Equal(["F-1", "F-2"],
                (await read.FactListAsync(new FactListRequest { Envelope = Owner }, cancellationToken: ct)).Facts
                .Select(f => f.DisplayId));
            var neighbours =
                (await read.GraphShowAsync(new GraphShowRequest { Envelope = Owner, Node = "fact:F-1" },
                    cancellationToken: ct)).Neighbors.Select(n => n.Node).ToList();
            Assert.Contains("fact:F-2", neighbours);
            Assert.Contains("task:DM-1", neighbours);
            // the fact index came back with the copy: the fact that holds the word is the best hit (what it links to follows it)
            Assert.Equal("F-1",
                (await read.FindAllAsync(new FindAllRequest { Envelope = Owner, Query = "tracked" },
                    cancellationToken: ct)).Hits[0].Id);
            // the restored file takes fact writes, numbering goes on after the copy's last fact, and its own backup verifies
            Assert.Equal("F-3",
                (await read.FactAddAsync(
                    new FactAddRequest { Envelope = Owner, Type = "project", Text = "Written after the restore." },
                    cancellationToken: ct)).Fact.DisplayId);
            var second = await again.Client.BackupAsync(new BackupRequest { Envelope = Owner, RunNow = true },
                cancellationToken: ct);
            Assert.True(second.LastVerified, string.Join("; ", second.Problems));
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    private static bool Elevated()
    {
        return OperatingSystem.IsWindows() &&
               new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static async Task<RpcException> AssertStatus<T>(StatusCode code, AsyncUnaryCall<T> call)
    {
        var ex = await Assert.ThrowsAsync<RpcException>(async () => await call);
        Assert.Equal(code, ex.StatusCode);
        return ex;
    }
}
