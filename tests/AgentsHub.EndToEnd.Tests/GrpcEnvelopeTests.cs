using Grpc.Core;
using static AgentsHub.EndToEnd.Tests.GrpcKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The envelope over the pipe: provenance, idempotency keys, migration before the pipe listens.</summary>
public sealed class GrpcEnvelopeTests
{
    [Fact]
    public async Task Envelope_FillsProvenance()
    {
        await using var hub = await TestHub.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        await hub.SeedAsync();
        var env = new Envelope
        { Session = "s-9", Account = "acc", Model = "model-x", Agent = "x", Tokens = 42, Cwd = TestHub.RepoPath };
        var task = (await hub.Client.AddAsync(new AddRequest { Envelope = env, Title = "from an agent" },
            cancellationToken: ct)).Task;
        var row = (await hub.LogAsync()).Single(r => r.Entity == "task" && r.EntityId == task.Id);
        Assert.Equal(("s-9", "acc", "model-x", "x", 42L), (row.Session, row.Account, row.Model, row.Agent, row.Tokens));
        Assert.Contains("by-agent", task.Labels);

        // empty envelope strings are unknown, never ""
        var bare = (await hub.Client.AddAsync(
            new AddRequest { Envelope = new Envelope { Agent = "x" }, ProjectKey = "DM", Title = "bare" },
            cancellationToken: ct)).Task;
        var bareRow = (await hub.LogAsync()).Single(r => r.Entity == "task" && r.EntityId == bare.Id);
        Assert.Equal((null, null, null, null), (bareRow.Session, bareRow.Account, bareRow.Model, bareRow.Tokens));
    }

    [Fact]
    public async Task Envelope_IdempotencyKey_AppliesAWriteOnce()
    {
        await using var hub = await TestHub.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        await hub.SeedAsync();
        var env = new Envelope(Owner) { IdempotencyKey = "k-1" };
        var first = await hub.Client.AddAsync(new AddRequest { Envelope = env, Title = "once" }, cancellationToken: ct);
        var second =
            await hub.Client.AddAsync(new AddRequest { Envelope = env, Title = "once" }, cancellationToken: ct);
        Assert.Equal(first.Task.DisplayId, second.Task.DisplayId);
        Assert.Single((await hub.Client.ListAsync(new ListRequest { Envelope = Owner }, cancellationToken: ct)).Tasks);
    }

    // an agent key in the site's key space (one sys_Idempotency table) must not replay or shadow a site write
    [Fact]
    public async Task Envelope_SiteIdempotencyKey_Refused()
    {
        await using var hub = await TestHub.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        await hub.SeedAsync();
        var rows = (await hub.LogAsync()).Count;
        var env = new Envelope(Owner) { IdempotencyKey = "site:0123456789abcdef:createTask:k" };
        var refused = await AssertStatus(StatusCode.FailedPrecondition,
            hub.Client.AddAsync(new AddRequest { Envelope = env, Title = "shadow" }, cancellationToken: ct));
        Assert.Contains("site:", refused.Status.Detail, StringComparison.Ordinal);
        Assert.Equal(rows, (await hub.LogAsync()).Count);
        Assert.Empty((await hub.Client.ListAsync(new ListRequest { Envelope = Owner }, cancellationToken: ct)).Tasks);
        // positive control: the same key without the prefix writes
        var ok = await hub.Client.AddAsync(
            new AddRequest
            { Envelope = new Envelope(Owner) { IdempotencyKey = "0123456789abcdef:createTask:k" }, Title = "mine" },
            cancellationToken: ct);
        Assert.Equal("mine", ok.Task.Title);
    }

    [Fact]
    public async Task MigratesBeforeListening()
    {
        await using var hub = TestHub.Create();
        var ct = TestContext.Current.CancellationToken;
        Assert.False(File.Exists(hub.Db.Path));
        // sent before the core starts: the connect waits for the pipe, so the call runs the moment the pipe opens
        var call = hub.Client.ProjectsAsync(new ProjectsRequest { Envelope = Owner },
            deadline: DateTime.UtcNow.AddSeconds(30), cancellationToken: ct);
        await hub.StartCoreAsync();
        Assert.Empty((await call).Projects);
    }
}
