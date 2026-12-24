using AgentsHub.Core;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Only the owner removes <c>needs-owner</c> over the pipe.</summary>
public sealed class MemoryCoreLabelTests : MemoryCoreTestBase
{
    [Fact]
    public async Task Label_NeedsOwnerRemoval_OwnerOnly_OtherLabelsOpen()
    {
        var caller = new FixedCaller { Owner = false };
        var s = await StartAsync(caller);
        var hub = ActivatorUtilities.CreateInstance<HubGrpcService>(s);
        var agent = new Envelope { Agent = "codex", Session = "s-agent", Cwd = Repo };
        var add = new AddRequest { Envelope = agent, Title = "Pick the retention" };
        add.Labels.Add(["needs-owner", "infra"]);
        var id = (await hub.Add(add, Call())).Task.DisplayId;

        var refused = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new LabelRequest { Envelope = agent, Ref = id, Label = "needs-owner", Present = false }, hub.Label));
        await hub.Label(new LabelRequest { Envelope = agent, Ref = id, Label = "infra", Present = false }, Call());
        await hub.Label(new LabelRequest { Envelope = agent, Ref = id, Label = "triage", Present = true }, Call());

        Assert.Equal(StatusCode.FailedPrecondition, refused.StatusCode);
        Assert.Equal(
            $"only the owner removes the needs-owner label: run aghub label {id} needs-owner --remove from an elevated terminal of the owner's account",
            refused.Status.Detail);
        Assert.Equal(["by-agent", "needs-owner", "triage"], await LabelsAsync());

        caller.Owner = true;
        await hub.Label(new LabelRequest { Envelope = Owner, Ref = id, Label = "needs-owner", Present = false },
            Call());
        Assert.Equal(["by-agent", "triage"], await LabelsAsync());

        async Task<string[]> LabelsAsync()
        {
            var show = new ShowRequest { Envelope = agent };
            show.Refs.Add(id);
            return [.. (await hub.Show(show, Call())).Items[0].Task.Labels.Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>A queued removal has no pipe identity and is refused.</summary>
    [Fact]
    public async Task Label_NeedsOwnerRemoval_WithoutTheOwnerRule_Refused()
    {
        var s = await StartAsync();
        var hub = Hub(s);
        var add = new AddRequest { Envelope = Owner, Title = "Pick the retention" };
        add.Labels.Add("needs-owner");
        var id = (await hub.Add(add, Call())).Task.DisplayId;

        var refused = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new LabelRequest { Envelope = Owner, Ref = id, Label = "needs-owner", Present = false }, hub.Label));

        Assert.Equal(StatusCode.FailedPrecondition, refused.StatusCode);
    }
}
