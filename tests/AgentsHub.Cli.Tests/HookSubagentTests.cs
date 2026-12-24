using System.Globalization;
using System.Text;
using System.Text.Json;
using AgentsHub.TestSupport;
using Grpc.Core;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.Cli.Tests;

public sealed class HookSubagentTests : IDisposable
{
    private const string Pack = "facts[1]{id,class,text,why}:\n  F-7,personal,Run builds with nice,others build too\n";

    private static readonly DateTimeOffset Now = new(2026, 10, 15, 15, 3, 25, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-subagent-").FullName;

    private string Transcript => Path.Combine(_root, "parent.jsonl");

    private string Local => Path.Combine(_root, "local");

    private DispatchClaims Claims => new(Path.Combine(Local, "AgentsHub", "hook", "claims"));

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private FakeHub Hub(string text = Pack, long pushId = 41)
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["Pack"] = _ => new PackReply
                {
                    Text = text, PushId = pushId,
                    Facts = { new PackFact { Id = "F-7", DataClass = "personal", Anchor = "path" } }
                }
            }
        };
        hub.Env["LOCALAPPDATA"] = Local;
        return hub;
    }

    private static async Task<(string Out, string Error)> HookAsync(FakeHub hub, string verb, string stdin)
    {
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new CliHost(output, error, name => hub.Env.GetValueOrDefault(name), hub.CurrentDirectory, () => hub);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(stdin));
        await HookCommand.RunAsync([verb], input, host, TestContext.Current.CancellationToken);
        return (output.ToString(), error.ToString());
    }

    private string StartInput(string agentType = "cafe-agents:reader", string agentId = "a1",
        string? transcript = null)
    {
        return JsonSerializer.Serialize(new
        {
            session_id = "s-main", transcript_path = transcript ?? Transcript, cwd = FakeHub.Repo,
            hook_event_name = "SubagentStart",
            agent_id = agentId, agent_type = agentType
        });
    }

    /// <summary>A dispatch record written <paramref name="at" />; defaults to now because the hook reads the wall clock.</summary>
    private static string Dispatch(string id, string? type, string prompt, DateTimeOffset? at = null)
    {
        return JsonSerializer.Serialize(new
        {
            type = "assistant",
            timestamp = (at ?? DateTimeOffset.UtcNow).ToString("O", CultureInfo.InvariantCulture),
            message = new
            {
                role = "assistant",
                content = new object[]
                {
                    new
                    {
                        type = "tool_use", id, name = "Agent",
                        input = type is null
                            ? (object)new { description = "d", prompt }
                            : new { description = "d", prompt, subagent_type = type }
                    }
                }
            }
        });
    }

    private static string Result(string id)
    {
        return JsonSerializer.Serialize(new
        {
            type = "user",
            message = new
            {
                role = "user",
                content = new object[] { new { type = "tool_result", tool_use_id = id, content = "launched" } }
            }
        });
    }

    private void Write(params string[] lines)
    {
        File.WriteAllText(Transcript, string.Join('\n', lines) + "\n");
    }

    private static string Context(string stdout, string eventName)
    {
        using var doc = JsonDocument.Parse(stdout);
        var output = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal(eventName, output.GetProperty("hookEventName").GetString());
        return output.GetProperty("additionalContext").GetString() ?? "";
    }

    private string? Choose(string tail, string agentType, string agent = "a1")
    {
        return SubagentBrief.Choose(SubagentBrief.Pending(tail, agentType), Now, "s-main", agent, Claims);
    }

    [Fact]
    public async Task Start_PackAnswersIn1600ms_PrintedWithinTheSubagentBudget()
    {
        Write(Dispatch("t1", "cafe-agents:reader", "Fix the pipe in src/Pipe.cs"));
        var hub = Hub();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        hub.Time = clock;
        hub.Delays["Pack"] = TimeSpan.FromMilliseconds(1600);
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new HookHost(output, error, name => hub.Env.GetValueOrDefault(name), () => hub) { Clock = clock };
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(StartInput()));

        var answer = hub.AdvanceAfterDelayedCallAsync(clock, TimeSpan.FromMilliseconds(1600));
        await HookCommand.RunAsync(["subagent-start"], input, host, startedUtc: clock.GetUtcNow().UtcDateTime);
        await answer;

        Assert.Equal(Pack.TrimEnd('\n'), Context(output.ToString(), "SubagentStart"));
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public async Task Start_PackCall_CarriesTheBudgetsEndAsItsDeadline()
    {
        Write(Dispatch("t1", "cafe-agents:reader", "Fix the pipe in src/Pipe.cs"));
        var hub = Hub();
        var output = new StringWriter { NewLine = "\n" };
        var host = new CliHost(output, new StringWriter(), name => hub.Env.GetValueOrDefault(name),
            hub.CurrentDirectory, () => hub);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(StartInput()));
        var started = DateTime.UtcNow;

        await HookCommand.RunAsync(["subagent-start"], input, host, startedUtc: started);

        Assert.Equal(Pack.TrimEnd('\n'), Context(output.ToString(), "SubagentStart"));
        Assert.Equal(started + HookCommand.SubagentBudget, hub.Deadlines["Pack"]);
    }

    [Fact]
    public void Brief_ThePendingDispatchOfTheAgentsType()
    {
        var tail = string.Join('\n', Dispatch("t1", "Explore", "old brief", Now), Result("t1"),
            Dispatch("t2", "cafe-agents:reader", "the brief", Now),
            Dispatch("t3", "cafe-agents:worker", "another type", Now));

        Assert.Equal("the brief", Choose(tail, "cafe-agents:reader"));
        Assert.Equal("another type", Choose(tail, "cafe-agents:worker", "a2"));
        Assert.Null(Choose(tail, "Explore", "a3"));
    }

    [Fact]
    public void Brief_NoTypeGiven_IsGeneralPurpose_TwoUnclaimedOfOneType_IsNone()
    {
        Assert.Equal("plain", Choose(Dispatch("t1", null, "plain", Now), "general-purpose"));
        // a parallel fan-out of one type, neither claimed: which brief is whose is not knowable yet
        Assert.Null(Choose(string.Join('\n', Dispatch("t5", "Explore", "a", Now), Dispatch("t6", "Explore", "b", Now)),
            "Explore"));
    }

    [Fact]
    public void Brief_OnlyTheSiblingsDispatch_ClaimedByIt_IsNone_ThenItsOwnOnceWritten()
    {
        var sibling = Dispatch("t1", "Explore", "the sibling's brief", Now);
        Assert.Equal("the sibling's brief", Choose(sibling, "Explore", "agent-a"));

        // B's hook: its own record is not on disk yet, A's is still unanswered - B never takes it
        Assert.Null(Choose(sibling, "Explore", "agent-b"));
        Assert.Equal("b's brief",
            Choose(string.Join('\n', sibling, Dispatch("t2", "Explore", "b's brief", Now)), "Explore", "agent-b"));
        Assert.Equal("the sibling's brief",
            Choose(string.Join('\n', sibling, Dispatch("t2", "Explore", "b's brief", Now)), "Explore", "agent-a"));
    }

    [Fact]
    public void Brief_OutsideTheWindow_IsNone()
    {
        Assert.Null(Choose(
            Dispatch("t1", "Explore", "stale", Now - SubagentBrief.Window - TimeSpan.FromMilliseconds(1)), "Explore"));
        Assert.Null(Choose(Dispatch("t2", "Explore", "future", Now + TimeSpan.FromSeconds(5)), "Explore"));
        Assert.Equal("fresh", Choose(Dispatch("t3", "Explore", "fresh", Now - SubagentBrief.Window), "Explore"));
    }

    [Fact]
    public void Brief_NoTimestamp_CutFirstLineAndJunk_Skipped()
    {
        var line = Dispatch("t9", "Explore", "kept", Now);
        Assert.Equal("kept", Choose("{\"type\":\"assist" + "\nnot json at all\n" + line, "Explore"));
        var untimed = line.Replace("\"timestamp\"", "\"when\"", StringComparison.Ordinal);
        Assert.Empty(SubagentBrief.Pending(untimed, "Explore"));
    }

    [Fact]
    public async Task SubagentStart_TranscriptHoldsOnlyTheSiblingsClaimedDispatch_NoPack()
    {
        Write(Dispatch("t1", "cafe-agents:reader", "the sibling's brief"));
        var hub = Hub();
        Assert.True(Claims.TryClaim("s-main", "t1", "agent-a"));

        Assert.Equal(("", ""), await HookAsync(hub, "subagent-start", StartInput(agentId: "agent-b")));
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task SubagentStart_NoLocalAppData_NoClaimStore_NoPack()
    {
        Write(Dispatch("t1", "cafe-agents:reader", "brief"));
        var hub = Hub();
        hub.Env["LOCALAPPDATA"] = null;

        Assert.Equal(("", ""), await HookAsync(hub, "subagent-start", StartInput()));
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task SubagentStart_PacksTheBrief_UnderTheAgentsKey_PrintsIt_ThenAcknowledges()
    {
        var file = Path.Combine(FakeHub.Repo, "src", "Pipe.cs");
        Write(Dispatch("t1", "cafe-agents:reader", $"task: read-quote\nRead {file} and DM-12, see F-3."));
        var hub = Hub();

        var run = await HookAsync(hub, "subagent-start", StartInput());

        Assert.Equal("", run.Error);
        Assert.Equal(Pack.TrimEnd('\n'), Context(run.Out, "SubagentStart"));
        Assert.Equal(["Pack", "PushAck"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
        var pack = Assert.IsType<PackRequest>(hub.Calls[0].Request);
        Assert.Equal(("s-main/a1", true, HookCommand.SubagentPackChars),
            (pack.Envelope.Session, pack.Hold, pack.BudgetChars));
        Assert.StartsWith("task: read-quote", pack.Brief, StringComparison.Ordinal);
        Assert.Equal([file], pack.Paths);
        Assert.Equal(["DM-12"], pack.TaskIds);
        Assert.Equal(["F-3"], pack.FactRefs);
        Assert.Equal("", pack.DataClass);
        var ack = Assert.IsType<PushAckRequest>(hub.Calls[1].Request);
        Assert.Equal(("s-main/a1", 41L), (ack.Envelope.Session, ack.PushId));
    }

    [Fact]
    public async Task SubagentStart_NoBriefFound_AsksNothing_PrintsNothing()
    {
        Write(Dispatch("t1", "Explore", "someone else's"));
        var hub = Hub();

        Assert.Equal(("", ""), await HookAsync(hub, "subagent-start", StartInput()));
        Assert.Equal(("", ""),
            await HookAsync(hub, "subagent-start", StartInput(transcript: Path.Combine(_root, "missing.jsonl"))));
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task SubagentStart_HubDownOrEmptyPack_PrintsNothing()
    {
        Write(Dispatch("t1", "cafe-agents:reader", "brief words here"));
        var down = new FakeHub
        { Replies = { ["Pack"] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "down")) } };
        down.Env["LOCALAPPDATA"] = Local;
        Assert.Equal(("", ""), await HookAsync(down, "subagent-start", StartInput()));
        var empty = Hub("", 0);
        Assert.Equal(("", ""), await HookAsync(empty, "subagent-start", StartInput()));
        Assert.Equal(["Pack"], empty.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
    }

    [Fact]
    public async Task SubagentStart_HubWithoutPack_AskedOnce_PushStaysOnForTheSession()
    {
        Write(Dispatch("t1", "cafe-agents:reader", "brief words here"));
        var hub = new FakeHub
        {
            Replies =
            {
                ["Pack"] =
                    _ => throw new RpcException(new Status(StatusCode.Unimplemented, "Method is unimplemented.")),
                ["Push"] = _ => new PushReply { Text = "facts[1]{id,text,why}:\n  F-7,x,\n" }
            }
        };
        hub.Env["LOCALAPPDATA"] = Path.Combine(_root, "local");
        var postTool = JsonSerializer.Serialize(new
        {
            session_id = "s-main", cwd = FakeHub.Repo, hook_event_name = "PostToolUse", tool_name = "Read",
            tool_input = new { file_path = Path.Combine(FakeHub.Repo, "a.cs") }
        });

        Assert.Equal(("", ""), await HookAsync(hub, "subagent-start", StartInput()));
        Write(Dispatch("t1", "cafe-agents:reader", "brief words here"), Result("t1"),
            Dispatch("t2", "cafe-agents:reader", "the next brief"));
        Assert.Equal(("", ""), await HookAsync(hub, "subagent-start", StartInput(agentId: "a2")));
        await HookAsync(hub, "post-tool", postTool);

        Assert.Equal(["Pack", "Push"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
    }

    [Fact]
    public async Task PostTool_InsideASubagent_PushesUnderTheAgentsKey_TheMainSessionsOutside()
    {
        var file = Path.Combine(FakeHub.Repo, "src", "Pipe.cs");

        string Input(string? agent)
        {
            return JsonSerializer.Serialize(new
            {
                session_id = "s-main", cwd = FakeHub.Repo, hook_event_name = "PostToolUse", tool_name = "Read",
                tool_input = new { file_path = file },
                agent_id = agent, agent_type = agent is null ? null : "Explore"
            });
        }

        var hub = new FakeHub
        { Replies = { ["Push"] = _ => new PushReply { Text = "facts[1]{id,text,why}:\n  F-7,x,\n", PushId = 5 } } };

        await HookAsync(hub, "post-tool", Input("a1"));
        await HookAsync(hub, "post-tool", Input(null));

        Assert.Equal(["s-main/a1", "s-main/a1", "s-main", "s-main"],
            hub.Calls.Select(c => c.Request switch
            {
                PushRequest p => p.Envelope.Session,
                PushAckRequest a => a.Envelope.Session,
                _ => "?"
            }), StringComparer.Ordinal);
    }

    [Fact]
    public void BudgetFor_SubagentStart_IsItsOwn_UnderTheThreeSecondTimeout_WithRoomForTheBriefWait()
    {
        Assert.Equal(HookCommand.SubagentBudget, HookCommand.BudgetFor(["subagent-start"]));
        Assert.True(HookCommand.SubagentBudget <
                    TimeSpan.FromSeconds(3) - TimeSpan.FromSeconds(1));
        Assert.True(SubagentBrief.Wait < HookCommand.SubagentBudget);
    }

    [Fact]
    public void ParseInput_ReadsTheAgentFields()
    {
        var input = HookCommand.ParseInput(Encoding.UTF8.GetBytes(StartInput(agentId: "a9")), true)!;

        Assert.Equal(("a9", "cafe-agents:reader", Transcript), (input.AgentId, input.AgentType, input.TranscriptPath));
        Assert.Equal("s-main/a9", input.PushSession);
    }

    [Fact]
    public async Task Pack_Verb_SendsTheBriefFile_ClassAndBudget_PrintsTheTable()
    {
        var brief = Path.Combine(_root, "brief.md");
        await File.WriteAllTextAsync(brief, "Fix src/Pipe.cs for DM-4.", TestContext.Current.CancellationToken);
        var hub = Hub();

        var (exit, output, error) = await hub.RunAsync("pack", "--for", brief, "--class", "work", "--budget", "800");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal(Pack, output);
        var r = hub.One<PackRequest>("Pack");
        Assert.Equal(("Fix src/Pipe.cs for DM-4.", "work", 800, false), (r.Brief, r.DataClass, r.BudgetChars, r.Hold));
        Assert.Equal([Path.Combine(FakeHub.Repo, "src", "Pipe.cs")], r.Paths);
        Assert.Equal(["DM-4"], r.TaskIds);
    }

    [Fact]
    public async Task Pack_Verb_Public_SaysNoFactCarriesItYet_EmptySaysSo()
    {
        var brief = Path.Combine(_root, "brief.md");
        await File.WriteAllTextAsync(brief, "anything", TestContext.Current.CancellationToken);
        var hub = Hub("", 0);
        hub.Replies["Pack"] = _ => new PackReply();

        var (exit, output, _) = await hub.RunAsync("pack", "--for", brief, "--class", "public", "--budget", "500");

        Assert.Equal(0, exit);
        Assert.Contains("no facts for this brief: no fact carries the class public", output, StringComparison.Ordinal);
        Assert.Contains("(a fact's class is its organisation's)", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--class", "secret", "--budget", "500")]
    [InlineData("--class", "work", "--budget", "10")]
    public async Task Pack_Verb_BadClassOrBudget_ExitsTwo_AsksNothing(string o1, string v1, string o2, string v2)
    {
        var brief = Path.Combine(_root, "brief.md");
        await File.WriteAllTextAsync(brief, "anything", TestContext.Current.CancellationToken);
        var hub = Hub();

        var (exit, _, error) = await hub.RunAsync("pack", "--for", brief, o1, v1, o2, v2);

        Assert.Equal(2, exit);
        Assert.NotEqual("", error, StringComparer.Ordinal);
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task Pack_Verb_MissingBriefFile_ExitsTwo()
    {
        var hub = Hub();

        var (exit, _, error) = await hub.RunAsync("pack", "--for", Path.Combine(_root, "none.md"), "--class", "work",
            "--budget", "500");

        Assert.Equal(2, exit);
        Assert.Contains("none.md", error, StringComparison.Ordinal);
        Assert.Empty(hub.Calls);
    }
}