using System.Diagnostics;
using System.IO.Pipes;
using Grpc.Core;
using static AgentsHub.EndToEnd.Tests.GrpcKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Each test runs a hub of its own.</summary>
public sealed class GrpcStatusTests
{
    [Fact]
    public async Task SetStatus_ManyRefs_AllOrNothing()
    {
        await using var hub = await TestHub.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        await hub.SeedAsync();
        await hub.Client.AddAsync(new AddRequest { Envelope = Owner, Title = "a" }, cancellationToken: ct);
        await hub.Client.AddAsync(new AddRequest { Envelope = Owner, Title = "b" }, cancellationToken: ct);
        await AssertStatus(StatusCode.NotFound,
            hub.Client.SetStatusAsync(
                new SetStatusRequest { Envelope = Owner, Refs = { "DM-1", "DM-9" }, Status = "done" },
                cancellationToken: ct));
        await AssertStatus(StatusCode.FailedPrecondition,
            hub.Client.SetStatusAsync(
                new SetStatusRequest
                { Envelope = Owner, Refs = { "DM-1", "DM-2" }, Status = "done", ExpectedRevision = 1 },
                cancellationToken: ct));
        Assert.All((await hub.Client.ListAsync(new ListRequest { Envelope = Owner }, cancellationToken: ct)).Tasks,
            t => Assert.Equal("open", t.Status));

        var closed = await hub.Client.SetStatusAsync(
            new SetStatusRequest { Envelope = Owner, Refs = { "1", "DM-2" }, Status = "done", Note = "where: x" },
            cancellationToken: ct);
        Assert.Equal(["DM-1", "DM-2"], closed.Tasks.Select(t => t.DisplayId));
        Assert.All(closed.Tasks, t => Assert.Equal("done", t.Status));
    }

    [Fact]
    public async Task BareNumber_ResolvesThroughCwd()
    {
        await using var hub = await TestHub.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        await hub.SeedAsync();
        await hub.Client.AddAsync(new AddRequest { Envelope = Owner, Title = "a" }, cancellationToken: ct);
        var inRepo = new Envelope(Owner) { Cwd = TestHub.RepoPath + @"\src" };
        Assert.Equal("DM-1",
            (await hub.Client.ShowAsync(new ShowRequest { Envelope = inRepo, Refs = { "1" } }, cancellationToken: ct))
            .Items[0].Task.DisplayId);
        Assert.Single(
            (await hub.Client.ReadyAsync(new ReadyRequest { Envelope = inRepo }, cancellationToken: ct)).Tasks);
        await hub.Client.AddAsync(new AddRequest { Envelope = Owner, Title = "b" }, cancellationToken: ct);
        var ready = await hub.Client.ReadyAsync(new ReadyRequest { Envelope = inRepo, Limit = 1 },
            cancellationToken: ct);
        Assert.Equal((1, 1), (ready.Tasks.Count, ready.Remaining));
        var noted = await hub.Client.NoteAsync(new NoteRequest { Envelope = inRepo, Ref = "1", Text = "n" },
            cancellationToken: ct);
        Assert.Equal("DM-1", noted.DisplayId);
        var linked = await hub.Client.LinkAsync(
            new LinkRequest { Envelope = inRepo, From = "1", Type = "related", To = "2" }, cancellationToken: ct);
        Assert.Equal(("DM-1", "DM-2"), (linked.From, linked.To));
        var found = await hub.Client.FindAsync(new FindRequest { Envelope = inRepo, Query = "n", Limit = 1 },
            cancellationToken: ct);
        Assert.Equal(0, found.Remaining);
        var elsewhere = new Envelope(Owner) { Cwd = @"C:\elsewhere" };
        await AssertStatus(StatusCode.FailedPrecondition,
            hub.Client.ShowAsync(new ShowRequest { Envelope = elsewhere, Refs = { "1" } }, cancellationToken: ct));
    }

    [Fact]
    public async Task Stop_ClosesThePipe()
    {
        var hub = await TestHub.StartAsync();
        var name = hub.PipeName;
        await hub.DisposeAsync();
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Assert.ThrowsAsync<TimeoutException>(() => pipe.ConnectAsync(200, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(hub.Db.Path));
    }

    /// <summary>Footprint baseline: the core exe's working set after start and 10 calls, idle.</summary>
    [Fact]
    public async Task Footprint_IdleWorkingSet()
    {
        var ct = TestContext.Current.CancellationToken;
        var exe = Path.Combine(AppContext.BaseDirectory, "AgentsHub.Core.exe");
        Assert.True(File.Exists(exe), exe);
        var pipeName = $"agents-hub-test-{Guid.NewGuid():N}";
        var dbPath = Path.Combine(Path.GetTempPath(), "aghub-tests", $"{Guid.NewGuid():N}.db");
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        info.ArgumentList.Add($"--Hub:PipeName={pipeName}");
        info.ArgumentList.Add($"--Hub:DataPath={dbPath}");
        info.ArgumentList.Add("--Logging:LogLevel:Default=Warning");
        using var core = Process.Start(info)!;
        core.OutputDataReceived += (_, _) => { };
        core.ErrorDataReceived += (_, _) => { };
        core.BeginOutputReadLine();
        core.BeginErrorReadLine();
        try
        {
            using var channel = TestHub.Channel(pipeName);
            var client = new Hub.HubClient(channel);
            await client.ProjectAddAsync(
                new ProjectAddRequest
                { Envelope = Owner, Key = "DM", Name = "Demo", RepoPath = TestHub.RepoPath },
                deadline: DateTime.UtcNow.AddSeconds(30), cancellationToken: ct);
            for (var i = 0; i < 4; i++)
                await client.AddAsync(new AddRequest { Envelope = Owner, Title = $"t{i}" }, cancellationToken: ct);
            for (var i = 0; i < 5; i++)
                await client.ReadyAsync(new ReadyRequest { Envelope = Owner }, cancellationToken: ct);
            // idle = every call answered; the figure is a printed baseline, so it is read at once rather than after a
            // guessed settle time
            core.Refresh();
            var mb = core.WorkingSet64 / (1024.0 * 1024.0);
            TestContext.Current.TestOutputHelper!.WriteLine(
                $"footprint: core idle working set after start + 10 calls = {mb:F1} MB");
            Assert.True(mb > 0);
        }
        finally
        {
            core.Kill(true);
            await core.WaitForExitAsync(CancellationToken.None);
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                File.Delete(dbPath + suffix);
        }
    }
}
