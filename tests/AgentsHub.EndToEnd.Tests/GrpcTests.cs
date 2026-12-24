using Grpc.Core;
using static AgentsHub.EndToEnd.Tests.GrpcKit;

namespace AgentsHub.EndToEnd.Tests;

public class GrpcTests
{
    [Fact]
    public async Task AddShowClose_RoundTripOverPipe()
    {
        await using var hub = await TestHub.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        await hub.SeedAsync();
        var added = (await hub.Client.AddAsync(new AddRequest
        {
            Envelope = Owner, ProjectKey = "DM", Title = "Parse the feed", Type = "Bug", Priority = "P1", Size = "S",
            Description = "the parser",
            Labels = { "needs-review" }, Notes = { "context: from the review" },
            Acceptance = "AC1: WHEN parsed THEN stored. check: this test"
        }, cancellationToken: ct)).Task;
        Assert.Equal(("DM-1", "Bug", "P1", "S", "the parser", "open"),
            (added.DisplayId, added.Type, added.Priority, added.Size, added.Description, added.Status));
        Assert.Equal(["needs-review"], added.Labels);
        Assert.Equal("AC1: WHEN parsed THEN stored. check: this test", added.Acceptance);

        var shown = Assert.Single((await hub.Client.ShowAsync(new ShowRequest { Envelope = Owner, Refs = { "DM-1" } },
            cancellationToken: ct)).Items);
        Assert.Equal(added, shown.Task);
        Assert.Equal("context: from the review", Assert.Single(shown.Notes).Text);

        var closed = Assert.Single((await hub.Client.SetStatusAsync(new SetStatusRequest
        {
            Envelope = Owner, Refs = { "DM-1" }, Status = "done", Reason = "shipped", ExpectedRevision = added.Revision
        }, cancellationToken: ct)).Tasks);
        var after = (await hub.Client.ShowAsync(new ShowRequest { Envelope = Owner, Refs = { "DM-1" } },
            cancellationToken: ct)).Items[0].Task;
        Assert.Equal(closed, after);
        Assert.Equal(("done", "shipped", true), (after.Status, after.ClosedReason, after.HasClosedAt));
    }

    [Fact]
    public async Task AckCapsule_WithoutADirectory_ChangesNothing()
    {
        await using var hub = await TestHub.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        await hub.SeedAsync();
        await hub.Client.AddAsync(new AddRequest { Envelope = Owner, ProjectKey = "DM", Title = "unseen" },
            cancellationToken: ct);
        var rows = (await hub.LogAsync()).Count;

        await hub.Client.AckCapsuleAsync(new AckCapsuleRequest { LastSeq = long.MaxValue }, cancellationToken: ct);
        await hub.Client.AckCapsuleAsync(
            new AckCapsuleRequest { Envelope = new Envelope { Session = "s", Cwd = " " }, LastSeq = long.MaxValue },
            cancellationToken: ct);

        Assert.Equal(rows, (await hub.LogAsync()).Count);
        Assert.Contains("unseen",
            (await hub.Client.CapsuleAsync(new PeekCapsuleRequest { Envelope = Owner }, cancellationToken: ct)).Text);
    }

    [Fact]
    public async Task Errors_MapToStatusCodes()
    {
        await using var hub = await TestHub.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        await hub.SeedAsync();
        var a = (await hub.Client.AddAsync(new AddRequest { Envelope = Owner, Title = "a" }, cancellationToken: ct))
            .Task;
        await hub.Client.AddAsync(new AddRequest { Envelope = Owner, Title = "b" }, cancellationToken: ct);
        await hub.Client.LinkAsync(new LinkRequest { Envelope = Owner, From = "DM-1", Type = "blocks", To = "DM-2" },
            cancellationToken: ct);
        await hub.Client.UpdateAsync(
            new UpdateRequest { Envelope = Owner, Ref = "DM-1", ExpectedRevision = a.Revision, Title = "a2" },
            cancellationToken: ct);

        await AssertStatus(StatusCode.NotFound,
            hub.Client.ShowAsync(new ShowRequest { Envelope = Owner, Refs = { "DM-99" } }, cancellationToken: ct));
        await AssertStatus(StatusCode.FailedPrecondition,
            hub.Client.LinkAsync(new LinkRequest { Envelope = Owner, From = "DM-2", Type = "blocks", To = "DM-1" },
                cancellationToken: ct));
        var stale = await AssertStatus(StatusCode.Aborted,
            hub.Client.UpdateAsync(
                new UpdateRequest { Envelope = Owner, Ref = "DM-1", ExpectedRevision = a.Revision, Title = "a3" },
                cancellationToken: ct));
        Assert.Contains("changed by another write", stale.Status.Detail);
        var refused = await AssertStatus(StatusCode.FailedPrecondition,
            hub.Client.SetStatusAsync(new SetStatusRequest { Envelope = Owner, Refs = { "DM-1" }, Status = "closed" },
                cancellationToken: ct));
        Assert.Contains("closed", refused.Status.Detail);
        await AssertStatus(StatusCode.FailedPrecondition,
            hub.Client.ShowAsync(new ShowRequest { Envelope = Owner, Refs = { "DM-?abc123" } }, cancellationToken: ct));
        var empty = await AssertStatus(StatusCode.FailedPrecondition,
            hub.Client.ImportAsync(new ImportRequest { Envelope = Owner, ProjectKey = "DM" }, cancellationToken: ct));
        Assert.Contains("nothing to import", empty.Status.Detail);
        // a P1 add without acceptance is refused over the pipe, naming the flag
        var noAc = await AssertStatus(StatusCode.FailedPrecondition,
            hub.Client.AddAsync(new AddRequest { Envelope = Owner, Title = "urgent", Priority = "P1" },
                cancellationToken: ct));
        Assert.Contains("--acceptance", noAc.Status.Detail);
        // no Hub:QueueDir configured: nothing to replay
        Assert.Equal(new ReplayQueueReply(),
            await hub.Client.ReplayQueueAsync(new ReplayQueueRequest { Envelope = Owner }, cancellationToken: ct));
    }
}
