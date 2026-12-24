using System.Text;
using System.Text.Json;
using Grpc.Core;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.Cli.Tests;

public sealed partial class HookPushTests
{
    private static string PreToolInput(string tool, object input, string session = "s-pre")
    {
        return JsonSerializer.Serialize(new
        {
            session_id = session, transcript_path = @"C:\t\x.jsonl", cwd = FakeHub.Repo, hook_event_name = "PreToolUse",
            tool_name = tool,
            tool_input = input, tool_use_id = "toolu_1"
        });
    }

    [Fact]
    public async Task PreTool_SendsToolAndArguments_PrintsTheRulesUnderPreToolUse()
    {
        var hub = Hub();
        hub.Replies["Push"] = _ => new PushReply { Text = Table, FactIds = { 7, 9 }, PushId = 41 };

        var run = await HookAsync(hub, "pre-tool",
            PreToolInput("Bash",
                new
                {
                    command = "grep -rn Pipe src", timeout = 5000, description = "find the pipe",
                    run_in_background = false
                }));

        Assert.Equal(("{\"hookSpecificOutput\":{\"hookEventName\":\"PreToolUse\",\"additionalContext\":"
                      + "\"facts[2]{id,text,why}:\\n  F-7,Run builds with nice,others build too\\n  F-9,check: The pipe is agents-hub,\"}}\n",
            ""), run);
        Assert.Equal(["Push", "PushAck"], Rpcs(hub));
        var push = (PushRequest)hub.Calls[0].Request;
        Assert.Equal(("Bash", "grep -rn Pipe src", true),
            (push.ToolName, push.ToolInput, push.Acks));
        Assert.Empty(push.Paths);
        Assert.Empty(push.Words);
        Assert.False(push.StartsTurn);
        Assert.Equal(41, ((PushAckRequest)hub.Calls[1].Request).PushId);
    }

    [Fact]
    public async Task PreTool_NothingFires_PrintsNothing()
    {
        var hub = Hub("");

        Assert.Equal(("", ""), await HookAsync(hub, "pre-tool", PreToolInput("Read", new { file_path = SourceFile })));
        Assert.Equal(SourceFile, hub.One<PushRequest>("Push").ToolInput);
    }

    [Fact]
    public async Task PreTool_NoToolName_NoCallNoOutput()
    {
        var hub = Hub();
        var stdin = JsonSerializer.Serialize(new
        {
            session_id = "s", cwd = FakeHub.Repo, hook_event_name = "PreToolUse", tool_input = new { command = "ls" }
        });

        Assert.Equal(("", ""), await HookAsync(hub, "pre-tool", stdin));
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task PreTool_InASubagent_PushesUnderTheAgentsKey()
    {
        var hub = Hub();
        hub.Replies["Push"] = _ => new PushReply { Text = Table, FactIds = { 7, 9 }, PushId = 41 };
        var stdin = JsonSerializer.Serialize(new
        {
            session_id = "s-pre", cwd = FakeHub.Repo, hook_event_name = "PreToolUse", tool_name = "Bash",
            tool_input = new { command = "grep x" },
            agent_id = "a1b2", agent_type = "cafe-agents:worker"
        });

        var (output, error) = await HookAsync(hub, "pre-tool", stdin);

        Assert.Contains("PreToolUse", output, StringComparison.Ordinal);
        Assert.Equal("", error);
        Assert.Equal(["Push", "PushAck"], Rpcs(hub));
        Assert.Equal("s-pre/a1b2", ((PushRequest)hub.Calls[0].Request).Envelope.Session);
        Assert.Equal("s-pre/a1b2", ((PushAckRequest)hub.Calls[1].Request).Envelope.Session);
    }

    [Fact]
    public async Task PreTool_HubAnswersIn400ms_PrintedWithinThePreToolBudget()
    {
        var hub = Hub();
        hub.Replies["Push"] = _ => new PushReply { Text = Table, FactIds = { 7, 9 }, PushId = 41 };
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        hub.Time = clock;
        hub.Delays["Push"] = TimeSpan.FromMilliseconds(400);
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new HookHost(output, error, name => hub.Env.GetValueOrDefault(name), () => hub) { Clock = clock };
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(PreToolInput("Bash", new { command = "grep x" })));

        var answer = hub.AdvanceAfterDelayedCallAsync(clock, TimeSpan.FromMilliseconds(400));
        await HookCommand.RunAsync(["pre-tool"], input, host, startedUtc: clock.GetUtcNow().UtcDateTime);
        await answer;

        Assert.Contains("\"hookEventName\":\"PreToolUse\"", output.ToString(), StringComparison.Ordinal);
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public async Task PreTool_CutByItsBudget_LogsTheCut()
    {
        var hub = Hub();
        hub.Stalls.Add("Push");
        var host = new CliHost(new StringWriter(), new StringWriter(), name => hub.Env.GetValueOrDefault(name),
            hub.CurrentDirectory, () => hub);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(PreToolInput("Bash", new { command = "grep x" })));

        await HookCommand.RunAsync(["pre-tool"], input, host, startedUtc: DateTime.UtcNow - HookCommand.PreToolBudget);

        var line = Assert.Single(await File.ReadAllLinesAsync(
            Path.Combine(_root, "local", "AgentsHub", HookCommand.CutLogFile), TestContext.Current.CancellationToken));
        Assert.Contains("\"verb\":\"pre-tool\"", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreTool_HubDown_SilentAndFast()
    {
        var hub = Hub();
        hub.Replies["Push"] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "down"));

        Assert.Equal(("", ""), await HookAsync(hub, "pre-tool", PreToolInput("Bash", new { command = "grep x" })));
    }

    [Theory]
    [InlineData("Write", "C:\\a\\b.txt")]
    [InlineData("Edit", "C:\\a\\b.txt")]
    [InlineData("Grep", "Foo\nsrc")]
    [InlineData("Agent", "cafe-agents:worker\ndo it")]
    [InlineData("NotebookEdit", "")]
    public void ParseInput_ToolInput_GovernedFieldsOnly(string tool, string expected)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            session_id = "s", cwd = "c", tool_name = tool,
            tool_input = new
            {
                file_path = @"C:\a\b.txt", old_string = "grep hidden", content = "grep hidden",
                description = "grep hidden", pattern = "Foo", path = "src",
                prompt = "do it", subagent_type = "cafe-agents:worker", nested = new { command = "hidden" },
                flag = true
            }
        });

        Assert.Equal(expected, HookCommand.ParseInput(json, true)!.ToolInput);
    }

    [Fact]
    public void ParseInput_BashCommand_Bounded()
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            session_id = "s", cwd = "c", tool_name = "Bash",
            tool_input = new { description = "x", command = new string('y', 3 * HookCommand.MaxToolInput) }
        });

        Assert.Equal(new string('y', HookCommand.MaxToolInput), HookCommand.ParseInput(json, true)!.ToolInput);
    }

    /// <summary>An event cut before its end may have lost its agent_id, so it pushes nothing (fail safe).</summary>
    [Fact]
    public async Task PreTool_EventLongerThanTheCap_NoCall()
    {
        var hub = Hub();
        var stdin = PreToolInput("Bash", new { command = "grep x", pad = new string('x', HookCommand.MaxInput) });

        Assert.Equal(("", ""), await HookAsync(hub, "pre-tool", stdin));
        Assert.Empty(hub.Calls);
    }
}
