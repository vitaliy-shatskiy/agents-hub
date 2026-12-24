using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory;
using AgentsHub.Memory.Push;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary><c>fact show</c> marks a pushed fact as used and never waits or fails on that write.</summary>
public sealed class MemoryCoreFactUsageTests : MemoryCoreTestBase
{
    /// <summary>A caller that acknowledges leaves no push row until <c>PushAck</c>.</summary>
    [Fact]
    public async Task Push_Acks_RecordsOnlyAfterPushAck_AndAnOlderCallerAtOnce()
    {
        var s = await StartAsync();
        var m = Memory(s);
        var (fact, file) = await LinkedFactAsync(s);
        var recorder = s.GetRequiredService<FactUsageRecorder>();
        var prompt = new PushRequest { Envelope = Owner, Paths = { file }, StartsTurn = true, Acks = true };

        Task<long> RowsAsync()
        {
            return ScalarAsync(
                "SELECT (SELECT count(*) FROM mem_PushedFact) + (SELECT count(*) FROM mem_HintedFact) + (SELECT count(*) FROM mem_FactUsage)");
        }

        // the hook's budget ended before it printed: no acknowledgement
        var lost = await m.Push(prompt, Call());
        Assert.Equal([fact], lost.FactIds.Select(id => $"F-{id}"), StringComparer.Ordinal);
        Assert.NotEqual(0, lost.PushId);
        Assert.Equal(0, await RowsAsync());

        // the next prompt sends the fact again; this time it is printed and acknowledged
        var sent = await m.Push(prompt, Call());
        Assert.Equal(lost.FactIds, sent.FactIds);
        await m.PushAck(new PushAckRequest { Envelope = Owner, PushId = lost.PushId },
            Call()); // too late: answered, nothing recorded
        await m.PushAck(new PushAckRequest { Envelope = Owner, PushId = sent.PushId },
            Call()); // the recorder is not running: answered all the same
        Assert.Equal(0, await RowsAsync());
        await recorder.StartAsync(Ct);
        try
        {
            await recorder.WhenIdleAsync(Ct);
            Assert.Equal((1, 1),
                (await ScalarAsync("SELECT count(*) FROM mem_PushedFact"),
                    await ScalarAsync("SELECT sum(PushCount) FROM mem_FactUsage")));
            Assert.Empty((await m.Push(prompt, Call())).FactIds); // once a session
        }
        finally
        {
            await recorder.StopAsync(Ct);
        }

        // an older aghub sends no `acks`: recorded by the push, no push named
        var other = new Envelope { Agent = "owner", Session = "s-older-aghub", Cwd = Repo };
        var old = await m.Push(new PushRequest { Envelope = other, Paths = { file } }, Call());
        Assert.Equal((0L, 1), (old.PushId, old.FactIds.Count));
        Assert.Equal(2, await ScalarAsync("SELECT count(*) FROM mem_PushedFact"));
    }

    private async Task<(string Fact, string File)> LinkedFactAsync(IServiceProvider s)
    {
        var m = Memory(s);
        var file = Path.Combine(Repo, "acked.cs");
        var fact = (await m.FactAdd(
                new FactAddRequest { Envelope = Owner, Type = "project", Text = "The acked file is generated." },
                Call()))
            .Fact.DisplayId;
        var (from, to) = (new NodeRef(NodeKinds.Fact, fact),
            new NodeRef(NodeKinds.File, TextRefScan.NormalizePath(file)!));
        var org = (await s.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => string.Equals(o.Name, "Personal", StringComparison.Ordinal)).Id;
        await s.GetRequiredService<IGraphService>().ReplaceEdgesAsync(org, "parser:test", "/acked.md",
            [new EdgeDraft(from, EdgeKinds.Cites, to)], ChangeContext.Hub, Ct,
            [new NodeDraft(from, fact), new NodeDraft(to, to.Key)]);
        return (fact, file);
    }

    private async Task<(string Fact, FactUsageRecorder Recorder)> PushedFactAsync(IServiceProvider s)
    {
        var m = Memory(s);
        var file = Path.Combine(Repo, "usage.cs");
        var fact = (await m.FactAdd(
                new FactAddRequest { Envelope = Owner, Type = "project", Text = "The usage file is generated." },
                Call()))
            .Fact.DisplayId;
        var (from, to) = (new NodeRef(NodeKinds.Fact, fact),
            new NodeRef(NodeKinds.File, TextRefScan.NormalizePath(file)!));
        var org = (await s.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => string.Equals(o.Name, "Personal", StringComparison.Ordinal)).Id;
        await s.GetRequiredService<IGraphService>().ReplaceEdgesAsync(org, "parser:test", "/usage.md",
            [new EdgeDraft(from, EdgeKinds.Cites, to)], ChangeContext.Hub, Ct,
            [new NodeDraft(from, fact), new NodeDraft(to, to.Key)]);
        var pushed = await m.Push(new PushRequest { Envelope = Owner, Paths = { file } }, Call());
        Assert.Equal([fact], pushed.FactIds.Select(id => $"F-{id}"), StringComparer.Ordinal);
        var recorder = s.GetRequiredService<FactUsageRecorder>();
        await recorder.StartAsync(Ct);
        return (fact, recorder);
    }

    [Fact]
    public async Task FactShow_MarksThePushedFactReferenced_AfterTheReply()
    {
        var s = await StartAsync();
        var (fact, recorder) = await PushedFactAsync(s);
        try
        {
            // another session was pushed nothing: its show marks nothing
            await Memory(s)
                .FactShow(
                    new FactShowRequest
                    { Envelope = new Envelope { Agent = "owner", Session = "s-other", Cwd = Repo }, Fact = fact },
                    Call());
            await recorder.WhenIdleAsync(Ct);
            Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM mem_PushedFact WHERE ReferencedAt IS NOT NULL"));

            var shown = (await Memory(s).FactShow(new FactShowRequest { Envelope = Owner, Fact = fact }, Call())).Fact;
            await recorder.WhenIdleAsync(Ct);

            Assert.Equal(fact, shown.DisplayId);
            Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM mem_PushedFact WHERE ReferencedAt IS NOT NULL"));
            Assert.Equal(1, await ScalarAsync("SELECT sum(UseCount) FROM mem_FactUsage"));
            // once a session
            await Memory(s).FactShow(new FactShowRequest { Envelope = Owner, Fact = fact }, Call());
            await recorder.WhenIdleAsync(Ct);
            Assert.Equal(1, await ScalarAsync("SELECT sum(UseCount) FROM mem_FactUsage"));
        }
        finally
        {
            await recorder.StopAsync(Ct);
        }
    }

    [Fact]
    public async Task FactShow_ABusyOrFailingUsageWrite_StillReturnsTheFactAtOnce_AndTheNextOneIsRecorded()
    {
        var gate = new FlakyUsagePush[1];
        var s = await StartAsync(configure: services => services.AddSingleton<IFactPush>(p => gate[0] =
            new FlakyUsagePush(new FactPushService(
                p.GetRequiredService<HubWriter>(), p.GetRequiredService<HubReader>(),
                p.GetRequiredService<IMemoryService>(),
                p.GetRequiredService<IGraphService>(), p.GetRequiredService<IUbtService>()))));
        var (fact, recorder) = await PushedFactAsync(s);
        try
        {
            // the usage write is stuck: the reply comes anyway
            var show = Memory(s).FactShow(new FactShowRequest { Envelope = Owner, Fact = fact }, Call());
            var shown = (await show.WaitAsync(TestTimeouts.Hang, Ct)).Fact;
            Assert.Equal(fact, shown.DisplayId);
            Assert.False(gate[0].Release.Task.IsCompleted);

            // then it fails: nothing is recorded, nothing reaches the caller, the recorder lives on
            gate[0].Release.SetResult();
            await recorder.WhenIdleAsync(Ct);
            Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM mem_PushedFact WHERE ReferencedAt IS NOT NULL"));
            await Memory(s).FactShow(new FactShowRequest { Envelope = Owner, Fact = fact }, Call());
            await recorder.WhenIdleAsync(Ct);
            Assert.Equal((2, 1),
                (gate[0].Calls,
                    await ScalarAsync("SELECT count(*) FROM mem_PushedFact WHERE ReferencedAt IS NOT NULL")));
        }
        finally
        {
            await recorder.StopAsync(Ct);
        }
    }

    /// <summary>A usage write that waits for <see cref="Release" /> and then fails.</summary>
    private sealed class FlakyUsagePush(IFactPush inner) : IFactPush
    {
        public int Calls;
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Failures { get; set; } = 1;

        public Task<int> NextTurnAsync(string sessionKey, ChangeContext ctx, CancellationToken ct)
        {
            return inner.NextTurnAsync(sessionKey, ctx, ct);
        }

        public Task<int> NewEpochAsync(string sessionKey, ChangeContext ctx, CancellationToken ct)
        {
            return inner.NewEpochAsync(sessionKey, ctx, ct);
        }

        public Task<PushResult> PushAsync(PushQuery query, ChangeContext ctx, CancellationToken ct)
        {
            return inner.PushAsync(query, ctx, ct);
        }

        public bool Delivered(string sessionKey, long pushId)
        {
            return inner.Delivered(sessionKey, pushId);
        }

        public Task<int> RecordAsync(string sessionKey, long pushId, ChangeContext ctx, CancellationToken ct)
        {
            return inner.RecordAsync(sessionKey, pushId, ctx, ct);
        }

        public Task<PackResult> PackAsync(PackQuery query, CancellationToken ct)
        {
            return inner.PackAsync(query, ct);
        }

        public async Task<int> UsedAsync(string sessionKey, IReadOnlyList<long> factIds, ChangeContext ctx,
            CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            if (Failures > 0)
            {
                Failures--;
                await Release.Task.WaitAsync(ct);
                throw new InvalidOperationException("the writer is busy");
            }

            return await inner.UsedAsync(sessionKey, factIds, ctx, ct);
        }
    }
}
