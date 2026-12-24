using System.Text;
using System.Text.Json;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.Time.Testing;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

public sealed partial class HookPushTests
{
    [Fact]
    public async Task Prompt_StartsTurn_AddsWordFacts()
    {
        var hub = Hub();

        var run = await HookAsync(hub, "prompt",
            PromptInput("Which pipe name does the hub serve, and which pipe is it?"));

        Assert.Equal("", run.Error);
        Assert.Equal(Table.TrimEnd('\n'), Context(run.Out, "UserPromptSubmit"));
        Assert.Equal(["Heartbeat", "Push"], Rpcs(hub));
        var push = (PushRequest)hub.Calls[1].Request;
        Assert.Equal(["Which", "pipe", "name", "does", "serve"], push.Words);
        Assert.True(push.StartsTurn);
        Assert.Empty(push.Paths);
        Assert.Equal(("s-prompt", FakeHub.Repo), (push.Envelope.Session, push.Envelope.Cwd));
    }

    /// <summary>
    ///     Claude Code also runs <c>UserPromptSubmit</c> on turns nobody typed; a background report and another session's
    ///     message
    ///     are told apart only by the prompt's leading tag.
    /// </summary>
    [Theory]
    [InlineData(
        "<task-notification>\n<task-id>a1b2</task-id>\n<status>completed</status>\n<result>which pipe name does the hub serve</result>\n</task-notification>")]
    [InlineData(
        " \r\n\t<task-notification>\n<summary>which pipe name does the hub serve</summary>\n</task-notification>")]
    [InlineData("<TASK-NOTIFICATION>which pipe name does the hub serve</TASK-NOTIFICATION>")]
    [InlineData("<cross-session-message from=\"peer\">which pipe name does the hub serve</cross-session-message>")]
    [InlineData("\n<cross-session-message>\nwhich pipe name does the hub serve\n</cross-session-message>")]
    [InlineData("<task-notification/> which pipe name does the hub serve")]
    public async Task Prompt_NotTyped_OnlyAnActivityAck_NoOutput(string prompt)
    {
        var hub = Hub();
        hub.Replies["Heartbeat"] = _ => new HeartbeatReply { Lines = { "DM-?abc234 -> DM-1" } };

        Assert.Equal(("", ""), await HookAsync(hub, "prompt", PromptInput(prompt)));
        Assert.Equal(["PushAck"], Rpcs(hub));
        Assert.Equal(0, ((PushAckRequest)hub.Calls[0].Request).PushId);
    }

    /// <summary>The run's own budget never ends here: only the not-typed cap can end the stalled acknowledgement.</summary>
    [Fact(Timeout = 5000)]
    public async Task Prompt_NotTyped_StalledHub_AckGivenUpWithinTheHookBudget()
    {
        var hub = Hub();
        hub.Stalls.Add("PushAck");

        var budget = TestContext.Current.CancellationToken;
        Assert.Equal(("", ""),
            await HookUnderAsync(hub, "prompt", PromptInput("<task-notification>done</task-notification>"), budget));
        Assert.Equal(["PushAck"], Rpcs(hub));
        Assert.False(budget.IsCancellationRequested);
    }

    /// <summary>The not-typed cap counts from the budget's start and moves with it: a test seam can start the budget later.</summary>
    [Theory]
    [InlineData(null, 300)]
    [InlineData(-2.0, 300)]
    [InlineData(3600.0, 3_600_300)]
    public void NotTypedAckCap_BudgetFromNow_OrFromALaterStart(double? startInSeconds, double expectedMs)
    {
        var now = new DateTime(2026, 11, 19, 20, 0, 0, DateTimeKind.Utc);
        DateTime? deadline = startInSeconds is { } s ? now.AddSeconds(s) + HookCommand.PromptBudget : null;

        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), NotTypedAck.Cap(deadline, now));
    }

    [Theory]
    [InlineData("why does <task-notification> start the turn")]
    [InlineData("<task-notifications are noisy> which pipe")]
    [InlineData("<cross-session which pipe name does the hub serve")]
    public async Task Prompt_TypedText_MentioningATag_StartsTheTurn(string prompt)
    {
        var hub = Hub();

        var run = await HookAsync(hub, "prompt", PromptInput(prompt));

        Assert.Equal(Table.TrimEnd('\n'), Context(run.Out, "UserPromptSubmit"));
        Assert.Equal(["Heartbeat", "Push"], Rpcs(hub));
        Assert.True(((PushRequest)hub.Calls[1].Request).StartsTurn);
    }

    [Theory]
    [InlineData("<task-notification")]
    [InlineData("  <cross-session-message")]
    public async Task Prompt_BareTag_CountsAsTyped(string prompt)
    {
        var hub = Hub("");

        Assert.Equal(("", ""), await HookAsync(hub, "prompt", PromptInput(prompt)));
        Assert.Equal(["Heartbeat", "Push"], Rpcs(hub));
        Assert.True(((PushRequest)hub.Calls[1].Request).StartsTurn);
    }

    /// <summary>
    ///     The prompt is the event's last field, so an event over <see cref="HookCommand.MaxInput" /> cuts it: its start still
    ///     decides.
    /// </summary>
    [Fact]
    public async Task Prompt_NotTyped_OverTheInputCap_OnlyAnActivityAck_NoOutput()
    {
        var hub = Hub();
        var stdin = PromptInput(
            $"<task-notification>\n<result>{new string('x', HookCommand.MaxInput)}</result>\n</task-notification>");
        Assert.True(Encoding.UTF8.GetByteCount(stdin) > HookCommand.MaxInput);

        Assert.Equal(("", ""), await HookAsync(hub, "prompt", stdin));
        Assert.Equal(["PushAck"], Rpcs(hub));
    }

    [Fact]
    public async Task Prompt_Typed_OverTheInputCap_SendsTheWordsOfItsStart()
    {
        var hub = Hub();

        var run = await HookAsync(hub, "prompt",
            PromptInput($"Which pipe name does the hub serve? {new string('x', HookCommand.MaxInput)}"));

        Assert.Equal(Table.TrimEnd('\n'), Context(run.Out, "UserPromptSubmit"));
        Assert.Equal(["Which", "pipe", "name", "does", "serve"], ((PushRequest)hub.Calls[1].Request).Words);
    }

    [Fact]
    public async Task Prompt_FewerThanTwoWords_StartsTheTurn_SendsNoWords()
    {
        var hub = Hub("");

        Assert.Equal(("", ""), await HookAsync(hub, "prompt", PromptInput("go on, sure")));
        Assert.Equal(["Heartbeat", "Push"], Rpcs(hub));
        var push = (PushRequest)hub.Calls[1].Request;
        Assert.Equal((true, 0), (push.StartsTurn, push.Words.Count));
    }

    [Fact]
    public async Task Prompt_MemoryOff_PlaceholderLinesStillPrinted_AskedOnce()
    {
        var hub = Hub();
        hub.Replies["Heartbeat"] = _ => new HeartbeatReply { Lines = { "DM-?abc234 -> DM-1" } };
        hub.Replies["Push"] = _ => throw new RpcException(new Status(StatusCode.Unimplemented, MemoryOff));

        var first = await HookAsync(hub, "prompt", PromptInput("which pipe name does the hub serve"));
        var second = await HookAsync(hub, "prompt", PromptInput("which pipe name does the hub serve"));

        Assert.Equal(("DM-?abc234 -> DM-1", ""), (Context(first.Out, "UserPromptSubmit"), first.Error));
        Assert.Equal(("DM-?abc234 -> DM-1", ""), (Context(second.Out, "UserPromptSubmit"), second.Error));
        Assert.Equal(["Heartbeat", "Push", "Heartbeat"], Rpcs(hub));
    }

    [Fact]
    public async Task Prompt_PlaceholderLines_PrintedAlone_TheTurnStillStarts()
    {
        var hub = Hub();
        hub.Replies["Heartbeat"] = _ => new HeartbeatReply { Lines = { "DM-?abc234 to DM-1" } };

        var run = await HookAsync(hub, "prompt", PromptInput("which pipe name does the hub serve"));

        Assert.Equal(
            ("{\"hookSpecificOutput\":{\"hookEventName\":\"UserPromptSubmit\",\"additionalContext\":\"DM-?abc234 to DM-1\"}}\n",
                ""), run);
        Assert.Equal(["Heartbeat", "Push"], Rpcs(hub));
        var push = (PushRequest)hub.Calls[1]
            .Request;
        Assert.Equal((true, 0), (push.StartsTurn, push.Words.Count));
    }

    [Fact]
    public async Task Prompt_TurnRefused_PlaceholderLinesAlreadyPrinted_OneStderrLine()
    {
        var hub = Hub();
        hub.Replies["Heartbeat"] = _ => new HeartbeatReply { Lines = { "DM-?abc234 -> DM-1" } };
        hub.Replies["Push"] = _ => throw new RpcException(new Status(StatusCode.Internal, "turn failed"));

        var run = await HookAsync(hub, "prompt", PromptInput("which pipe name does the hub serve"));

        Assert.Equal("DM-?abc234 -> DM-1", Context(run.Out, "UserPromptSubmit"));
        Assert.Equal("aghub hook prompt: hub refused (Internal): turn failed\n", run.Error);
    }

    [Fact]
    public async Task Prompt_PushRefused_NothingOnStdout_OneStderrLine()
    {
        var hub = Hub();
        hub.Replies["Push"] = _ => throw new RpcException(new Status(StatusCode.Internal, "push failed"));

        var run = await HookAsync(hub, "prompt", PromptInput("which pipe name does the hub serve"));

        Assert.Equal(("", "aghub hook prompt: hub refused (Internal): push failed\n"), run);
    }

    [Fact]
    public async Task Prompt_FactsArriveWithTheDeadline_NothingPrinted()
    {
        using var budget = new CancellationTokenSource();
        var hub = Hub();
        hub.Replies["Push"] = _ =>
        {
            budget.Cancel();
            return new PushReply { Text = Table };
        };

        Assert.Equal(("", ""),
            await HookUnderAsync(hub, "prompt", PromptInput("which pipe name does the hub serve"), budget.Token));
        Assert.Equal(["Heartbeat", "Push"], Rpcs(hub));
    }

    [Fact]
    public async Task Prompt_SessionTheHubDoesNotKnow_IsRegistered_ThenPushed()
    {
        var hub = Hub();
        var started = false;
        hub.Replies["SessionStart"] = _ =>
        {
            started = true;
            return new CapsuleReply { Text = "capsule" };
        };
        hub.Replies["Heartbeat"] = _ =>
            started
                ? new HeartbeatReply()
                : throw new RpcException(new Status(StatusCode.NotFound, "session s-prompt"));

        var (stdout, stderr) = await HookAsync(hub, "prompt", PromptInput("which pipe name does the hub serve"));

        Assert.Equal(["Heartbeat", "SessionStart", "Heartbeat", "Push"], Rpcs(hub));
        Assert.Equal("s-prompt", ((SessionStartRequest)hub.Calls[1].Request).Envelope.Session);
        Assert.Contains("F-7", Context(stdout, "UserPromptSubmit"), StringComparison.Ordinal);
        Assert.DoesNotContain("capsule", stdout, StringComparison.Ordinal);
        Assert.Equal("", stderr);
    }

    [Fact]
    public async Task Prompt_HeartbeatRefusedOtherwise_NoSessionStart_OneErrorLine()
    {
        var hub = Hub();
        hub.Replies["Heartbeat"] = _ =>
            throw new RpcException(new Status(StatusCode.FailedPrecondition, "session key is required"));

        var (stdout, stderr) = await HookAsync(hub, "prompt", PromptInput("which pipe name does the hub serve"));

        Assert.Equal(["Heartbeat"], Rpcs(hub));
        Assert.Equal(("", "aghub hook prompt: hub refused (FailedPrecondition): session key is required\n"),
            (stdout, stderr));
    }

    [Fact]
    public async Task Prompt_SessionUnknown_StartUnanswered_NothingMore()
    {
        var hub = Hub();
        hub.Replies["Heartbeat"] = _ => throw new RpcException(new Status(StatusCode.NotFound, "session s-prompt"));
        hub.Replies["SessionStart"] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "hub restarting"));

        Assert.Equal(("", ""), await HookAsync(hub, "prompt", PromptInput("which pipe name does the hub serve")));
        Assert.Equal(["Heartbeat", "SessionStart"], Rpcs(hub));
    }

    [Fact]
    public async Task Prompt_SessionStillUnknownAfterTheStart_NoPush_OneErrorLine()
    {
        var hub = Hub();
        hub.Replies["Heartbeat"] = _ => throw new RpcException(new Status(StatusCode.NotFound, "session s-prompt"));

        var (stdout, stderr) = await HookAsync(hub, "prompt", PromptInput("which pipe name does the hub serve"));

        Assert.Equal(["Heartbeat", "SessionStart", "Heartbeat"], Rpcs(hub));
        Assert.Equal("", stdout);
        Assert.Equal("aghub hook prompt: hub refused (NotFound): session s-prompt\n", stderr);
    }

    [Fact]
    public async Task Prompt_HeartbeatOutOfReach_NoMemoryCall()
    {
        var hub = Hub();
        hub.Replies["Heartbeat"] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "hub down"));

        Assert.Equal(("", ""), await HookAsync(hub, "prompt", PromptInput("which pipe name does the hub serve")));
        Assert.Equal(["Heartbeat"], Rpcs(hub));
    }

    [Fact]
    public async Task Prompt_SendsWhatItNames_TaskIdsPathsFactIds()
    {
        var hub = Hub();

        await HookAsync(hub, "prompt", PromptInput("Fix DM-12 in src/Pipe.cs, as F-7 says."));

        var push = (PushRequest)hub.Calls[1].Request;
        Assert.Equal(["DM-12"], push.TaskIds);
        Assert.Equal([Path.GetFullPath(Path.Combine(FakeHub.Repo, "src", "Pipe.cs"))], push.Paths);
        Assert.Equal(["F-7"], push.FactRefs);
        Assert.True(push.StartsTurn);
    }

    [Fact]
    public void Anchors_TaskIdsPathsAndFactIds_OnceEach_Capped()
    {
        var (tasks, paths, facts) = HookCommand.Anchors(
            "Доделай (DM-1069), потом LAB1-19. и dm-7, e5-base, X-1, DM-; смотри `src/Hooks/Push.cs`, \"C:\\work\\notes\\plan.md\". "
            + "и https://example.com/a/b.html, and/or, v1/v2; F-12 и [F-7], F-12 DM-1069 F-x", FakeHub.Repo);

        Assert.Equal(["DM-1069", "LAB1-19"], tasks);
        Assert.Equal(
            [Path.GetFullPath(Path.Combine(FakeHub.Repo, "src", "Hooks", "Push.cs")), @"C:\work\notes\plan.md"],
            paths);
        Assert.Equal(["F-12", "F-7"], facts);
        var many = HookCommand.Anchors(
            string.Join(' ', Enumerable.Range(1, 9).Select(i => $"AB-{i} F-{i} dir/f{i}.txt")), FakeHub.Repo);
        Assert.Equal((5, 5, 5), (many.Tasks.Count, many.Paths.Count, many.Facts.Count));
        Assert.Equal((0, 0, 0), (HookCommand.Anchors(null, null).Tasks.Count,
            HookCommand.Anchors(new string(' ', 4000) + "DM-1 F-1", null).Tasks.Count,
            HookCommand.Anchors("a/b.txt", null).Paths.Count));
    }

    [Fact]
    public void Anchors_WithProjectKeysKnown_OnlyTheirTaskIdsGo_NoKeysKnown_AllDo()
    {
        const string prompt = "UTF-8 SHA-256 GPT-4 DM-12 LAB1-19 AB-1 AB-2 AB-3 AB-4 AB-5 AB-6";
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "DM", "LAB1" };

        Assert.Equal(["DM-12", "LAB1-19"],
            HookCommand.Anchors(prompt, null, known).Tasks);
        Assert.Equal(["UTF-8", "SHA-256", "GPT-4", "DM-12", "LAB1-19"],
            HookCommand.Anchors(prompt, null, new HashSet<string>(StringComparer.Ordinal)).Tasks);
        Assert.Equal(HookCommand.Anchors(prompt, null).Tasks, HookCommand.Anchors(prompt, null).Tasks);

        var path = Path.Combine(Path.GetTempPath(), "aghub-keys-" + Guid.NewGuid().ToString("N"), "projects.json");
        try
        {
            var cache = new ProjectCache(path);
            Assert.Empty(cache.Keys());
            cache.Record([(@"C:\work\a", "DM"), (@"C:\work\b", "UBT"), (@"C:\work\c", "DM")]);
            Assert.Equal(["DM", "UBT"], cache.Keys().Order(StringComparer.Ordinal), StringComparer.Ordinal);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Fact]
    public void Words_BoundedByCountLengthAndPromptSize()
    {
        var many = string.Join(' ', Enumerable.Range(0, 100).Select(i => $"word{i:D3}x"));
        var words = HookCommand.Words($"abc 1234 (Привет), привет! {new string('z', 65)} {many}");

        Assert.Equal(24, words.Count);
        Assert.Equal(["Привет", "word000x"], words.Take(2), StringComparer.Ordinal);
        Assert.Empty(HookCommand.Words(null));
        Assert.Empty(HookCommand.Words(new string(' ', 4000) + "late words never read"));
    }

    [Fact]
    public void ParseInput_CutEvent_GivesTheFieldsBeforeTheCut()
    {
        var json = Encoding.UTF8.GetBytes(ToolInput("Edit", SourceFile));
        var inContent = Encoding.UTF8.GetString(json).IndexOf("new text", StringComparison.Ordinal) + 3;
        var inPath = Encoding.UTF8.GetString(json).IndexOf("file_path", StringComparison.Ordinal) + 14;

        Assert.Equal(
            new HookInput("s-tool", FakeHub.Repo, null, "Edit", SourceFile)
            { TranscriptPath = @"C:\t\x.jsonl", ToolInput = SourceFile, Cut = true },
            HookCommand.ParseInput(json.AsSpan(0, inContent), false));
        Assert.Equal(
            new HookInput("s-tool", FakeHub.Repo, null, "Edit")
            { TranscriptPath = @"C:\t\x.jsonl", ToolInput = "", Cut = true },
            HookCommand.ParseInput(json.AsSpan(0, inPath), false));
        Assert.Null(HookCommand.ParseInput(json.AsSpan(0, 20), false));
        Assert.ThrowsAny<JsonException>(() =>
            HookCommand.ParseInput(Encoding.UTF8.GetBytes(ToolInput("Edit", SourceFile)).AsSpan(0, inContent), true));
    }

    private static byte[] RawPromptEvent(string escaped, bool whole)
    {
        return Encoding.UTF8.GetBytes("{\"session_id\":\"s\",\"cwd\":\"C:\\\\work\",\"prompt\":\"" + escaped +
                                      (whole ? "\"}" : ""));
    }

    [Theory]
    [InlineData(@"<task-notification>\udc00 done", "<task-notification>\uFFFD done")]
    [InlineData(@"<task-notification>\ud800x done", "<task-notification>\uFFFDx done")]
    [InlineData(@"<task-notification>\uD800\u0041 done", "<task-notification>\uFFFDA done")]
    [InlineData(@"<task-notification>\udc00\ud800 done", "<task-notification>\uFFFD\uFFFD done")]
    [InlineData(@"<task-notification>\\udc00 done", @"<task-notification>\udc00 done")]
    [InlineData(@"<task-notification>\ud800x", "<task-notification>\uFFFDx")]
    public void ParseInput_LoneSurrogateEscape_DecodedAsReplacement(string escaped, string decoded)
    {
        foreach (var whole in (bool[])[false, true])
        {
            var prompt = HookCommand.ParseInput(RawPromptEvent(escaped, whole), whole)?.Prompt;

            Assert.Equal(decoded, prompt);
            Assert.True(HookCommand.IsNotTyped(prompt));
        }
    }

    [Fact]
    public void ParseInput_EscapedSurrogatePair_DecodedExactly()
    {
        foreach (var whole in (bool[])[false, true])
            Assert.Equal("<task-notification>\U0001F600 done",
                HookCommand.ParseInput(RawPromptEvent(@"<task-notification>\ud83d\uDE00 done", whole), whole)?.Prompt);
    }

    [Theory]
    [InlineData(@"<task-notification>ab\ud83d")]
    [InlineData(@"<task-notification>ab\ud83d\ude0")]
    [InlineData(@"<task-notification>ab\ud83d\")]
    [InlineData(@"<task-notification>ab\u00")]
    public void ParseInput_CutSplitsAnEscape_KeepsTheStartBeforeIt(string escaped)
    {
        Assert.Equal("<task-notification>ab",
            HookCommand.ParseInput(RawPromptEvent(escaped, false), false)?.Prompt);
    }

    [Fact]
    public void ParseInput_CutSplitsAUtf8Sequence_KeepsTheStartBeforeIt()
    {
        var json = RawPromptEvent("<task-notification>ab\u20AC", false);

        Assert.Equal("<task-notification>ab", HookCommand.ParseInput(json.AsSpan(0, json.Length - 1), false)?.Prompt);
    }

    [Fact]
    public async Task Prompt_NotTyped_OverTheInputCap_LoneSurrogate_NoCallNoOutput()
    {
        var hub = Hub();
        var stdin = PromptInput(
                $"<task-notification>LONE<result>{new string('x', HookCommand.MaxInput)}</result>\n</task-notification>")
            .Replace("LONE", @"\udc00", StringComparison.Ordinal);

        Assert.Equal(("", ""), await HookAsync(hub, "prompt", stdin));
        Assert.Equal(["PushAck"], Rpcs(hub));
    }

    [Fact]
    public async Task Prompt_CutFallsInsideASurrogatePair_ThePairIsLeftOut()
    {
        var hub = Hub();
        var head = "which pipe " + new string('x', 4000 - 1 - "which pipe ".Length);

        await HookAsync(hub, "prompt", PromptInput(head + "\U0001F600 and more"));

        var push = Assert.IsType<PushRequest>(
            Assert.Single(hub.Calls, c => string.Equals(c.Rpc, "Push", StringComparison.Ordinal)).Request);
        Assert.Equal(head, push.Prompt);
        Assert.Equal(push.Prompt, PushRequest.Parser.ParseFrom(push.ToByteArray()).Prompt);
    }

    /// <summary>A hub that accepts the connection but never answers costs a prompt <see cref="HookCommand.HeartbeatCap" />, not the whole budget. The clock is fake and starts in 2100.</summary>
    [Fact]
    public async Task Prompt_HeartbeatNeverAnswered_GivenUpAtTheHeartbeatCap_NoPush()
    {
        var hub = Hub();
        var started = new DateTime(2100, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var clock = new FakeTimeProvider(new DateTimeOffset(started));
        hub.Time = clock;
        hub.Delays["Heartbeat"] = TimeSpan.FromHours(1);
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new HookHost(output, error, name => hub.Env.GetValueOrDefault(name), () => hub) { Clock = clock };
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(PromptInput("which pipe name does the hub serve")));

        var capReached = hub.AdvanceAfterDelayedCallAsync(clock, HookCommand.HeartbeatCap);
        await HookCommand.RunAsync(["prompt"], input, host, startedUtc: started)
            .WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
        await capReached;

        Assert.True(HookCommand.HeartbeatCap < HookCommand.PromptBudget);
        Assert.Equal(["Heartbeat"], Rpcs(hub));
        Assert.Equal(("", ""), (output.ToString(), error.ToString()));
    }

    [Theory]
    [InlineData("/goal ship the fix", "ship the fix")]
    [InlineData("/goal clear", "")]
    public async Task Prompt_GoalHeartbeatPastTheCap_GoalStillPushed(string prompt, string goal)
    {
        var hub = Hub();
        var started = new DateTime(2100, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var clock = new FakeTimeProvider(new DateTimeOffset(started));
        hub.Time = clock;
        hub.Delays["Heartbeat"] = TimeSpan.FromSeconds(5);
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new HookHost(output, error, name => hub.Env.GetValueOrDefault(name), () => hub) { Clock = clock };
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(PromptInput(prompt)));

        var capReached = hub.AdvanceAfterDelayedCallAsync(clock, HookCommand.HeartbeatCap);
        await HookCommand.RunAsync(["prompt"], input, host, startedUtc: started)
            .WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
        await capReached;

        Assert.Equal(["Heartbeat", "Push"], Rpcs(hub));
        var push = Assert.IsType<PushRequest>(hub.Calls[1].Request);
        Assert.Equal((goal, true, true), (push.Goal, push.GoalReplaces, push.StartsTurn));
        Assert.Equal(("", ""), (output.ToString(), error.ToString()));
    }
}
