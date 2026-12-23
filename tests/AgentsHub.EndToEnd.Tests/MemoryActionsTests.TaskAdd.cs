using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Search;
using AgentsHub.Search.Embeddings;
using AgentsHub.Sessions;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The near-duplicate check of an agent's task add and its <c>discovered-from</c> link.</summary>
public sealed partial class MemoryActionsTests
{
    private static Envelope AgentEnvelope(Hub hub, string? key = null)
    {
        return new Envelope { Agent = "claude", Session = "s-agent", Cwd = hub.Repo, IdempotencyKey = key ?? "" };
    }

    private static HubGrpcService TaskHub(Hub hub, IVectorIndex index)
    {
        return new HubGrpcService(hub.Services.GetRequiredService<IUbtService>(),
            hub.Services.GetRequiredService<ISessionService>(), hub.Services.GetRequiredService<QueueReplayer>(),
            nearTasks: new TaskNearDuplicates(hub.Services.GetRequiredService<TaskEmbeddingStore>(),
                new OneVectorModel(), index),
            reader: hub.Services.GetRequiredService<HubReader>());
    }

    [Fact]
    public async Task TaskAdd_AgentsNearDuplicate_RefusedNamingIt_ForceOwnerAndQueueAdd()
    {
        var hub = await StartAsync();
        var ubt = hub.Services.GetRequiredService<IUbtService>();
        var first = await ubt.CreateTaskAsync(new NewTask("DM", "Harden the pipe ACL"), ChangeContext.Owner, Ct);
        var tasks = TaskHub(hub, new TaskHitIndex { TaskId = first.Id });
        var rows = (await ubt.ListAsync(new TaskQuery("DM", null, null), Ct)).Count;

        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            tasks.Add(new AddRequest { Envelope = AgentEnvelope(hub), Title = "The pipe ACL: harden." }, Call()));
        var forced =
            await tasks.Add(
                new AddRequest
                { Envelope = AgentEnvelope(hub), Title = "The pipe ACL: harden.", Force = true }, Call());
        var owners = await tasks.Add(new AddRequest { Envelope = hub.Owner, Title = "The pipe ACL: harden." }, Call());
        var queued = await tasks.Add(new AddRequest { Envelope = AgentEnvelope(hub), Title = "The pipe ACL: harden." },
            new ReplayCallContext("Add", Ct) { FromQueue = true });

        Assert.Equal(
            $"near-duplicate of live {first.DisplayId} \"Harden the pipe ACL\" (cosine 0.97): add to it (aghub note {first.DisplayId} --text ...), or add with --force",
            refused.Message);
        Assert.Equal(rows + 3, (await ubt.ListAsync(new TaskQuery("DM", null, null), Ct)).Count);
        Assert.All(new[] { forced, owners, queued }, r => Assert.Equal("", r.NearCheckNotRun));
    }

    [Fact]
    public async Task TaskAdd_RetryOfAnAppliedAdd_NotItsOwnDuplicate_AnotherKeyRefused()
    {
        var hub = await StartAsync();
        var index = new TaskHitIndex();
        var tasks = TaskHub(hub, index);
        var first = await tasks.Add(
            new AddRequest { Envelope = AgentEnvelope(hub, "k-1"), Title = "Rotate the pipe key" }, Call());
        index.TaskId = first.Task.Id; // from now on the vector layer finds the task the first call made

        var retry = await tasks.Add(
            new AddRequest { Envelope = AgentEnvelope(hub, "k-1"), Title = "Rotate the pipe key" }, Call());
        var other = await Assert.ThrowsAsync<RefusedException>(() =>
            tasks.Add(new AddRequest { Envelope = AgentEnvelope(hub, "k-2"), Title = "Rotate the pipe key" }, Call()));

        Assert.Equal(first.Task.DisplayId, retry.Task.DisplayId);
        Assert.StartsWith($"near-duplicate of live {first.Task.DisplayId} ", other.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TaskAdd_ClosedTaskHit_Added()
    {
        var hub = await StartAsync();
        var ubt = hub.Services.GetRequiredService<IUbtService>();
        var first = await ubt.CreateTaskAsync(new NewTask("DM", "Harden the pipe ACL"), ChangeContext.Owner, Ct);
        await ubt.SetStatusAsync(new TaskRef(first.DisplayId), ItemStatus.Dropped, null, null, ChangeContext.Owner, Ct);

        var added = await TaskHub(hub, new TaskHitIndex { TaskId = first.Id })
            .Add(new AddRequest { Envelope = AgentEnvelope(hub), Title = "Harden the pipe ACL" }, Call());

        Assert.NotEqual(first.DisplayId, added.Task.DisplayId);
        Assert.Equal("", added.NearCheckNotRun);
    }

    /// <summary>Without an embedding model the check fails open and says why.</summary>
    [Fact]
    public async Task TaskAdd_HostWiring_NoModel_NotRun_DiscoveredFromClaimOrNamed()
    {
        var hub = await StartAsync();
        var ubt = hub.Services.GetRequiredService<IUbtService>();
        var held = await ubt.CreateTaskAsync(new NewTask("DM", "Held by the agent"), ChangeContext.Owner, Ct);
        var named = await ubt.CreateTaskAsync(new NewTask("DM", "Named"), ChangeContext.Owner, Ct);
        var tasks = ActivatorUtilities.CreateInstance<HubGrpcService>(hub.Services);
        var claimed = await tasks.Claim(new ClaimRequest { Envelope = AgentEnvelope(hub), Ref = held.DisplayId },
            Call());

        var fromClaim = await tasks.Add(new AddRequest { Envelope = AgentEnvelope(hub), Title = "Found while on it" },
            Call());
        var fromNamed =
            await tasks.Add(
                new AddRequest
                {
                    Envelope = AgentEnvelope(hub), Title = "Found from the named one", DiscoveredFrom = named.DisplayId
                }, Call());
        var owners = await tasks.Add(new AddRequest { Envelope = hub.Owner, Title = "The owner's own" }, Call());
        var shown = await tasks.Show(new ShowRequest { Envelope = hub.Owner, Refs = { fromClaim.Task.DisplayId } },
            Call());

        Assert.Equal("in_progress", claimed.Task.Status);
        Assert.StartsWith("no embedding model is configured", fromClaim.NearCheckNotRun, StringComparison.Ordinal);
        Assert.Equal((held.DisplayId, named.DisplayId, ""),
            (fromClaim.DiscoveredFrom, fromNamed.DiscoveredFrom, owners.DiscoveredFrom));
        Assert.Equal("", owners.NearCheckNotRun);
        var link = Assert.Single(shown.Items.Single().Links);
        Assert.Equal((fromClaim.Task.DisplayId, held.DisplayId, LinkTypes.DiscoveredFrom),
            (link.From, link.To, link.Type));
    }

    /// <summary>A refusal cuts a long title at 77 text elements: never inside a surrogate pair.</summary>
    [Fact]
    public void Short_CutsOnTextElements()
    {
        var title = new string('a', 76) + "😀" + new string('b', 10);

        var cut = HubGrpcService.Short(title);

        Assert.Equal(new string('a', 76) + "😀...", cut);
        Assert.Equal("short", HubGrpcService.Short("short"));
    }

    /// <summary>Answers one task (none while <see cref="TaskId" /> is 0) at cosine 0.97, whatever is asked.</summary>
    private sealed class TaskHitIndex : IVectorIndex
    {
        public long TaskId { get; set; }

        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct)
        {
            return SearchAsync(query, k, null, ct);
        }

        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k,
            IReadOnlyCollection<long>? orgIds, CancellationToken ct)
        {
            return Task.FromResult<IReadOnlyList<VectorHit>>(TaskId == 0 ? [] : [new VectorHit(TaskId, 0.97f)]);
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
