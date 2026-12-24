using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Memory.Push;
using AgentsHub.Sessions;
using AgentsHub.Ubt;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A session start after a compaction re-arms rules once; only the owner marks a rule for subagents.</summary>
public sealed class MemoryCoreEpochTests : MemoryCoreTestBase
{
    private static HubGrpcService HubWithPush(IServiceProvider s)
    {
        return new HubGrpcService(s.GetRequiredService<IUbtService>(), s.GetRequiredService<ISessionService>(),
            s.GetRequiredService<QueueReplayer>(), push: s.GetRequiredService<IFactPush>());
    }

    [Fact]
    public async Task SessionStart_AfterCompaction_RuleGoesOnceMore_ResumeDoesNot()
    {
        var s = await StartAsync();
        var m = Memory(s);
        var hub = HubWithPush(s);
        var rule = (await m.FactAdd(
            new FactAddRequest
            {
                Envelope = Owner, Type = "feedback", Text = "Search through the graph.", TriggerTool = "Bash",
                TriggerMatch = "grep"
            }, Call())).Fact;

        Task<PushReply> CallAsync()
        {
            return m.Push(new PushRequest { Envelope = Owner, ToolName = "Bash", ToolInput = "grep x" }, Call());
        }

        var first = await CallAsync();
        await hub.SessionStart(new SessionStartRequest { Envelope = Owner, Source = "resume" }, Call());
        var afterResume = await CallAsync();
        await hub.SessionStart(new SessionStartRequest { Envelope = Owner, Source = "compact" }, Call());
        var afterCompact = await CallAsync();
        var then = await CallAsync();

        Assert.Equal(new[] { rule.Id }, first.FactIds);
        Assert.Empty(afterResume.FactIds);
        Assert.Equal(new[] { rule.Id }, afterCompact.FactIds);
        Assert.Empty(then.FactIds);
    }

    [Fact]
    public async Task RuleTriggerSubagents_SetOnlyByTheOwner()
    {
        var caller = new FixedCaller { Owner = true };
        var s = await StartAsync(caller);
        var m = Memory(s);
        var agent = new Envelope { Agent = "codex", Session = "s-agent", Cwd = Repo };
        var rule = (await m.FactAdd(
            new FactAddRequest
            {
                Envelope = Owner, Type = "feedback", Text = "Own tools are extensible.", TriggerTool = "Edit",
                TriggerMatch = "x", TriggerSubagents = true
            }, Call())).Fact;
        caller.Owner = false;

        var off = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(
                new FactUpdateRequest
                {
                    Envelope = agent, Fact = rule.DisplayId, ExpectedRevision = rule.Revision, TriggerSubagents = false
                }, m.FactUpdate));

        Assert.True(rule.TriggerSubagents);
        Assert.Contains("only the owner", off.Status.Detail, StringComparison.Ordinal);
    }
}
