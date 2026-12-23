using AgentsHub.Core;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A <c>standing</c> fact opens the capsule; a prompt's goal comes back and is in no change-log row.</summary>
public sealed class MemoryCoreStandingTests : MemoryCoreTestBase
{
    [Fact]
    public async Task StandingFact_FlaggedOverThePipe_OpensTheCapsule_AndIsListedByKind()
    {
        var s = await StartAsync();
        var m = Memory(s);
        await m.FactAdd(
            new FactAddRequest
            { Envelope = Owner, Type = "feedback", Text = "Answer in short sentences.", Kind = "standing" },
            Call());
        var plain = (await m.FactAdd(
            new FactAddRequest { Envelope = Owner, Type = "feedback", Text = "Ask before a deploy." }, Call())).Fact;

        var first = await Hub(s).Capsule(new PeekCapsuleRequest { Envelope = Owner }, Call());
        await m.FactUpdate(
            new FactUpdateRequest
            { Envelope = Owner, Fact = plain.DisplayId, ExpectedRevision = plain.Revision, Kind = "standing" },
            Call());
        var second = await Hub(s).Capsule(new PeekCapsuleRequest { Envelope = Owner }, Call());

        Assert.Contains("standing[1]{id,text}:\n  F-1,Answer in short sentences.\nchanged[", first.Text);
        Assert.Contains("standing[2]{id,text}:\n  F-1,Answer in short sentences.\n  F-2,Ask before a deploy.\nchanged[",
            second.Text);
        Assert.Equal(["F-1", "F-2"],
            (await m.FactList(new FactListRequest { Envelope = Owner, Kind = "standing" }, Call())).Facts.Select(f =>
                f.DisplayId));
        Assert.Equal("standing",
            (await m.FactShow(new FactShowRequest { Envelope = Owner, Fact = "F-2" }, Call())).Fact.Kind);
    }

    /// <summary>A rule trigger is set or cleared only by the owner.</summary>
    [Fact]
    public async Task RuleTrigger_SetOrClearedOnlyByTheOwner()
    {
        var caller = new FixedCaller { Owner = true };
        var s = await StartAsync(caller);
        var m = Memory(s);
        var agent = new Envelope { Agent = "codex", Session = "s-agent", Cwd = Repo };
        var rule = (await m.FactAdd(
            new FactAddRequest
            {
                Envelope = Owner, Type = "feedback", Text = "Search through the graph.", TriggerTool = "Bash",
                TriggerMatch = "grep"
            }, Call())).Fact;
        caller.Owner = false;

        var add = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(
                new FactAddRequest
                {
                    Envelope = agent, Type = "feedback", Text = "Never rebase.", TriggerTool = "Bash",
                    TriggerMatch = "rebase"
                }, m.FactAdd));
        var clear = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(
                new FactUpdateRequest
                { Envelope = agent, Fact = rule.DisplayId, ExpectedRevision = rule.Revision, TriggerTool = "" },
                m.FactUpdate));
        var reworded =
            (await m.FactUpdate(
                new FactUpdateRequest
                {
                    Envelope = agent, Fact = rule.DisplayId, ExpectedRevision = rule.Revision,
                    Text = "Search through the graph, never grep."
                }, Call())).Fact;

        Assert.All(new[] { add, clear },
            refused => Assert.Contains("only the owner", refused.Status.Detail, StringComparison.Ordinal));
        Assert.Equal(("Bash", "grep"), (rule.TriggerTool, rule.TriggerMatch));
        Assert.Equal(("Bash", "grep"),
            (reworded.TriggerTool, reworded.TriggerMatch)); // a new wording by an agent keeps the owner's trigger
    }

    [Fact]
    public async Task StandingKind_SetOrChangedOnlyByTheOwner_EveryOtherFactWriteStaysOpen()
    {
        var caller = new FixedCaller { Owner = true };
        var s = await StartAsync(caller);
        var m = Memory(s);
        var agent = new Envelope { Agent = "codex", Session = "s-agent", Cwd = Repo };
        var standing =
            (await m.FactAdd(
                new FactAddRequest
                { Envelope = Owner, Type = "feedback", Text = "Answer in short sentences.", Kind = "standing" },
                Call())).Fact;
        var plain = (await m.FactAdd(
            new FactAddRequest { Envelope = Owner, Type = "feedback", Text = "Ask before a deploy." }, Call())).Fact;
        caller.Owner = false;

        // an agent: flagging a new fact, flagging an old one, changing or clearing the kind of a standing one - refused, naming the owner's command
        var add = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(
                new FactAddRequest { Envelope = agent, Type = "feedback", Text = "Never rebase.", Kind = "standing" },
                m.FactAdd));
        var flag = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(
                new FactUpdateRequest
                { Envelope = agent, Fact = plain.DisplayId, ExpectedRevision = plain.Revision, Kind = "standing" },
                m.FactUpdate));
        var change = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(
                new FactUpdateRequest
                {
                    Envelope = agent, Fact = standing.DisplayId, ExpectedRevision = standing.Revision, Kind = "habit"
                }, m.FactUpdate));
        var clear = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(
                new FactUpdateRequest
                { Envelope = agent, Fact = standing.DisplayId, ExpectedRevision = standing.Revision, Kind = "" },
                m.FactUpdate));
        Assert.All(new[] { add, flag, change, clear }, refused =>
        {
            Assert.Equal(StatusCode.FailedPrecondition, refused.StatusCode);
            Assert.Contains("only the owner", refused.Status.Detail, StringComparison.Ordinal);
            Assert.Contains("from an elevated terminal of the owner's account", refused.Status.Detail,
                StringComparison.Ordinal);
        });
        Assert.Contains("run aghub fact add", add.Status.Detail, StringComparison.Ordinal);
        Assert.Contains($"run aghub fact update {plain.DisplayId} --rev {plain.Revision} --kind standing",
            flag.Status.Detail, StringComparison.Ordinal);
        Assert.Contains($"run aghub fact update {standing.DisplayId} --rev {standing.Revision} --kind habit",
            change.Status.Detail, StringComparison.Ordinal);
        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM mem_Fact WHERE Kind = 'standing'"));
        Assert.Equal(2, await ScalarAsync("SELECT count(*) FROM mem_Fact"));

        // the same agent, everything else: another kind or none on a new fact, a kind on a plain fact, the text of a standing fact (the kind stays)
        var habit = (await m.FactAdd(
            new FactAddRequest { Envelope = agent, Type = "feedback", Text = "Of another kind.", Kind = "habit" },
            Call())).Fact;
        var kindless =
            (await m.FactAdd(new FactAddRequest { Envelope = agent, Type = "feedback", Text = "Of no kind." }, Call()))
            .Fact;
        var tagged =
            (await m.FactUpdate(
                new FactUpdateRequest
                { Envelope = agent, Fact = plain.DisplayId, ExpectedRevision = plain.Revision, Kind = "habit" },
                Call())).Fact;
        var cleared =
            (await m.FactUpdate(
                new FactUpdateRequest
                { Envelope = agent, Fact = habit.DisplayId, ExpectedRevision = habit.Revision, Kind = "" }, Call()))
            .Fact;
        var reworded =
            (await m.FactUpdate(
                new FactUpdateRequest
                {
                    Envelope = agent, Fact = standing.DisplayId, ExpectedRevision = standing.Revision,
                    Text = "Answer in two sentences."
                }, Call())).Fact;
        Assert.Equal(("habit", ""), (tagged.Kind, cleared.Kind));
        Assert.Equal(("Answer in two sentences.", "standing"), (reworded.Text, reworded.Kind));
        Assert.Equal("", kindless.Kind);

        // the owner: any of them
        caller.Owner = true;
        var flagged =
            (await m.FactUpdate(
                new FactUpdateRequest
                {
                    Envelope = Owner, Fact = kindless.DisplayId, ExpectedRevision = kindless.Revision, Kind = "standing"
                }, Call())).Fact;
        var unflagged =
            (await m.FactUpdate(
                new FactUpdateRequest
                { Envelope = Owner, Fact = reworded.DisplayId, ExpectedRevision = reworded.Revision, Kind = "" },
                Call())).Fact;
        Assert.Equal(("standing", ""), (flagged.Kind, unflagged.Kind));
    }

    /// <summary>The goal line comes again until <c>PushAck</c> names it.</summary>
    [Fact]
    public async Task GoalPin_ToACallerThatAcknowledges_StaysOwedUntilPushAck()
    {
        var s = await StartAsync();
        var m = Memory(s);

        Task<PushReply> Prompt(string goal)
        {
            return m.Push(new PushRequest { Envelope = Owner, StartsTurn = true, Acks = true, Goal = goal }, Call());
        }

        var first = await Prompt("paint the garden gate");
        for (var prompt = 2; prompt <= 9; prompt++)
            await Prompt($"prompt {prompt}");
        var tenth = await Prompt("prompt 10");
        var eleventh = await Prompt("prompt 11"); // the tenth was never acknowledged
        await m.PushAck(new PushAckRequest { Envelope = Owner, PushId = eleventh.PushId }, Call());
        var twelfth = await Prompt("prompt 12");

        Assert.Equal((false, 0L), (first.HasGoal, first.PushId));
        Assert.Equal(("paint the garden gate", "paint the garden gate", false),
            (tenth.Goal, eleventh.Goal, twelfth.HasGoal));
        Assert.NotEqual(0, tenth.PushId);
        Assert.NotEqual(0, eleventh.PushId);

        // acknowledged, not yet written (the recorder is not running): the twelfth is not given the line twice, the row still owes it
        Task<long> OwedAsync()
        {
            return ScalarAsync(
                "SELECT count(*) FROM mem_PushTurn WHERE Goal = 'paint the garden gate' AND GoalOwed = 1");
        }

        Assert.Equal(1, await OwedAsync());
        var recorder = s.GetRequiredService<FactUsageRecorder>();
        await recorder.StartAsync(Ct);
        try
        {
            await recorder.WhenIdleAsync(Ct);
            Assert.Equal(0, await OwedAsync());
        }
        finally
        {
            await recorder.StopAsync(Ct);
        }
    }

    [Fact]
    public async Task GoalPin_OfferedByAPrompt_ComesBackOnTheTenth_AndAfterACompaction_AndIsInNoChangeLogRow()
    {
        var s = await StartAsync();
        var (hub, m) = (Hub(s), Memory(s));
        Assert.False((await hub.SessionStart(new SessionStartRequest { Envelope = Owner, Source = "startup" }, Call()))
            .HasGoal);

        var given = new List<PushReply>();
        for (var prompt = 1; prompt <= 10; prompt++)
            given.Add(await m.Push(
                new PushRequest
                {
                    Envelope = Owner, StartsTurn = true,
                    Goal = prompt == 1 ? "  tidy the\n\tgarden shed  " + new string('z', 400) : $"prompt {prompt}"
                }, Call()));

        var goal = "tidy the garden shed " + new string('z', 300 - "tidy the garden shed ".Length - 1) +
                   "…"; // one line, 300 characters, cut with a marker
        Assert.All(given.Take(9), r => Assert.False(r.HasGoal));
        Assert.Equal(goal, given[9].Goal);
        var compacted =
            await hub.SessionStart(new SessionStartRequest { Envelope = Owner, Source = "compact" }, Call());
        Assert.Equal(goal, compacted.Goal);
        Assert.DoesNotContain("garden shed", compacted.Text);
        Assert.False((await hub.SessionStart(new SessionStartRequest { Envelope = Owner, Source = "clear" }, Call()))
            .HasGoal);
        Assert.False((await hub.Capsule(new PeekCapsuleRequest { Envelope = Owner }, Call())).HasGoal);
        // the prompt's words stay in the session's push row only
        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM mem_PushTurn WHERE Goal LIKE '%garden shed%'"));
        Assert.Equal(0,
            await ScalarAsync(
                "SELECT count(*) FROM log_Change WHERE After LIKE '%garden shed%' OR ifnull(Changed, '') LIKE '%garden shed%'"));
    }
}
