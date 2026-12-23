using System.Text;
using System.Text.Json;
using AgentsHub.TestSupport;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

public sealed partial class HookPushTests : IDisposable
{
    private const string Table =
        "facts[2]{id,text,why}:\n  F-7,Run builds with nice,others build too\n  F-9,check: The pipe is agents-hub,\n";

    private const string MemoryOff =
        "memory is not enabled on this hub: set Memory:Enabled to true in the machine config and restart the hub";

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-hook-").FullName;

    private string SourceFile => Path.Combine(_root, "repo", "src", "Pipe.cs");

    private string MemoryCard => Path.Combine(_root, "profile", "projects", "C--work", "memory", "pipe-name.md");

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private FakeHub Hub(string text = Table)
    {
        var hub = new FakeHub { Replies = { ["Push"] = _ => new PushReply { Text = text, FactIds = { 7, 9 } } } };
        hub.Env["LOCALAPPDATA"] = Path.Combine(_root, "local");
        return hub;
    }

    private static Task<(string Out, string Error)> HookAsync(FakeHub hub, string verb, string stdin)
    {
        return HookUnderAsync(hub, verb, stdin, TestContext.Current.CancellationToken);
    }

    private static async Task<(string Out, string Error)> HookUnderAsync(FakeHub hub, string verb, string stdin,
        CancellationToken budget)
    {
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new CliHost(output, error, name => hub.Env.GetValueOrDefault(name), hub.CurrentDirectory, () => hub);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(stdin));
        await HookCommand.RunAsync([verb], input, host, budget);
        return (output.ToString(), error.ToString());
    }

    private static string ToolInput(string tool, string? file, string session = "s-tool", object? response = null)
    {
        return JsonSerializer.Serialize(new
        {
            session_id = session, transcript_path = @"C:\t\x.jsonl", cwd = FakeHub.Repo,
            hook_event_name = "PostToolUse", tool_name = tool,
            tool_input = new { file_path = file, content = "new text" },
            tool_response = response ?? new { type = "update" }
        });
    }

    private static string PromptInput(string prompt, string session = "s-prompt")
    {
        return JsonSerializer.Serialize(new
        {
            session_id = session, cwd = FakeHub.Repo, hook_event_name = "UserPromptSubmit", prompt
        });
    }

    private static string Context(string stdout, string eventName)
    {
        using var doc = JsonDocument.Parse(stdout);
        var output = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal(eventName, output.GetProperty("hookEventName").GetString());
        return output.GetProperty("additionalContext").GetString() ?? "";
    }

    private static string[] Rpcs(FakeHub hub)
    {
        return [.. hub.Calls.Select(c => c.Rpc)];
    }

    [Theory]
    [InlineData("Read")]
    [InlineData("Edit")]
    [InlineData("Write")]
    public async Task PostTool_FileTool_PrintsTheHubsLinesAndNothingElse(string tool)
    {
        var hub = Hub();

        var run = await HookAsync(hub, "post-tool", ToolInput(tool, SourceFile));

        Assert.Equal(("{\"hookSpecificOutput\":{\"hookEventName\":\"PostToolUse\",\"additionalContext\":"
                      + "\"facts[2]{id,text,why}:\\n  F-7,Run builds with nice,others build too\\n  F-9,check: The pipe is agents-hub,\"}}\n",
            ""), run);
        var push = hub.One<PushRequest>("Push");
        Assert.Equal([SourceFile], push.Paths);
        Assert.Empty(push.Words);
        Assert.Equal(("s-tool", FakeHub.Repo),
            (push.Envelope.Session, push.Envelope.Cwd));
    }

    [Theory]
    [InlineData("Bash")]
    [InlineData("Grep")]
    [InlineData("read")]
    [InlineData("NotebookEdit")]
    public async Task PostTool_OtherTool_NoCallNoOutput(string tool)
    {
        var hub = Hub();

        Assert.Equal(("", ""), await HookAsync(hub, "post-tool", ToolInput(tool, SourceFile)));
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task PostTool_NothingLinked_PrintsNothing()
    {
        var hub = Hub("");

        Assert.Equal(("", ""), await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile)));
        Assert.Equal(["Push"], Rpcs(hub));
    }

    [Fact]
    public async Task PostTool_MemoryOff_Silent_AndTheSessionAsksOnce()
    {
        var hub = Hub();
        hub.Replies["Push"] = _ => throw new RpcException(new Status(StatusCode.Unimplemented, MemoryOff));

        var first = await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile));
        var second = await HookAsync(hub, "post-tool", ToolInput("Edit", SourceFile));
        var prompt = await HookAsync(hub, "prompt", PromptInput("which pipe name does the agents hub serve", "s-tool"));

        Assert.Equal((("", ""), ("", ""), ("", "")), (first, second, prompt));
        Assert.Equal(["Push", "Heartbeat"], Rpcs(hub));

        await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile, "another-session"));
        Assert.Equal(["Push", "Heartbeat", "Push"], Rpcs(hub));
    }

    [Fact]
    public async Task PostTool_MemoryOff_AskedAgainOnceTheMarkerIsOld()
    {
        var hub = Hub();
        hub.Replies["Push"] = _ => throw new RpcException(new Status(StatusCode.Unimplemented, MemoryOff));
        await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile));
        var marker =
            MemorySwitchCache.For(name => hub.Env.GetValueOrDefault(name))!.PathFor("s-tool", MemorySwitchCache.Push);
        Assert.True(File.Exists(marker));
        Assert.DoesNotContain("s-tool", marker, StringComparison.Ordinal);
        hub.Replies["Push"] = _ => new PushReply { Text = Table };

        File.SetLastWriteTimeUtc(marker, DateTime.UtcNow - MemorySwitchCache.Lifetime - TimeSpan.FromMinutes(1));
        var later = await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile));

        Assert.Equal(Table.TrimEnd('\n'), Context(later.Out, "PostToolUse"));
    }

    [Fact]
    public void MarkOff_AnOldMarkerThatCannotBeRemoved_TheSweepGoesOn()
    {
        var cache = new MemorySwitchCache(Path.Combine(_root, "markers"));
        Assert.True(cache.MarkOff("first", MemorySwitchCache.Push));
        Assert.True(cache.MarkOff("second", MemorySwitchCache.Push));
        var (held, old) = (cache.PathFor("first", MemorySwitchCache.Push),
            cache.PathFor("second", MemorySwitchCache.Push));
        foreach (var marker in (string[])[held, old])
            File.SetLastWriteTimeUtc(marker, DateTime.UtcNow - TimeSpan.FromDays(3));

        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(cache.MarkOff("third", MemorySwitchCache.Push));
        }

        Assert.Equal((true, false, true),
            (File.Exists(held), File.Exists(old), cache.IsOff("third", MemorySwitchCache.Push)));
    }

    [Fact]
    public async Task PostTool_MarkerDatedInTheFuture_TheHubIsAsked()
    {
        var hub = Hub();
        var cache = MemorySwitchCache.For(name => hub.Env.GetValueOrDefault(name))!;
        Assert.True(cache.MarkOff("s-tool", MemorySwitchCache.Push));
        File.SetLastWriteTimeUtc(cache.PathFor("s-tool", MemorySwitchCache.Push),
            DateTime.UtcNow + TimeSpan.FromDays(2));

        await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile));

        Assert.Equal(["Push"], Rpcs(hub));
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.Cancelled)]
    public async Task PostTool_HubOutOfReach_Silent_AndAskedAgainNextTime(StatusCode code)
    {
        var hub = Hub();
        hub.Replies["Push"] = _ => throw new RpcException(new Status(code, "pipe busy"));

        Assert.Equal(("", ""), await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile)));
        Assert.Equal(("", ""), await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile)));
        Assert.Equal(["Push", "Push"], Rpcs(hub));
    }

    [Fact]
    public async Task PostTool_HubRefuses_NothingOnStdout_OneStderrLine()
    {
        var hub = Hub();
        hub.Replies["Push"] = _ =>
            throw new RpcException(new Status(StatusCode.FailedPrecondition, "a turn belongs to a session"));

        var run = await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile));

        Assert.Equal(("", "aghub hook post-tool: hub refused (FailedPrecondition): a turn belongs to a session\n"),
            run);
    }

    [Fact]
    public async Task PostTool_ReplyArrivesWithTheDeadline_NothingPrinted()
    {
        using var budget = new CancellationTokenSource();
        var hub = Hub();
        hub.Replies["Push"] = _ =>
        {
            budget.Cancel();
            return new PushReply { Text = Table };
        };

        Assert.Equal(("", ""), await HookUnderAsync(hub, "post-tool", ToolInput("Read", SourceFile), budget.Token));
        Assert.Equal(["Push"], Rpcs(hub));
    }

    private FakeHub AckingHub(string text = Table)
    {
        var hub = Hub();
        hub.Replies["Push"] = _ => new PushReply { Text = text, FactIds = { 7, 9 }, PushId = 4711 };
        return hub;
    }

    [Fact]
    public async Task PostTool_PrintedPush_IsAcknowledged()
    {
        var hub = AckingHub();

        var run = await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile));

        Assert.Equal(Table.TrimEnd('\n'), Context(run.Out, "PostToolUse"));
        Assert.Equal(["Push", "PushAck"], Rpcs(hub));
        Assert.True(((PushRequest)hub.Calls[0].Request).Acks);
        var ack = (PushAckRequest)hub.Calls[1].Request;
        Assert.Equal((4711L, "s-tool"), (ack.PushId, ack.Envelope.Session));
    }

    [Fact]
    public async Task Prompt_PrintedPush_IsAcknowledged()
    {
        var hub = AckingHub();

        var run = await HookAsync(hub, "prompt", PromptInput("which pipe name does the agents hub serve"));

        Assert.Equal(Table.TrimEnd('\n'), Context(run.Out, "UserPromptSubmit"));
        Assert.Equal(["Heartbeat", "Push", "PushAck"], Rpcs(hub));
        Assert.True(((PushRequest)hub.Calls[1].Request).Acks);
        var ack = (PushAckRequest)hub.Calls[2].Request;
        Assert.Equal((4711L, "s-prompt"), (ack.PushId, ack.Envelope.Session));
    }

    [Theory]
    [InlineData("post-tool")]
    [InlineData("prompt")]
    public async Task Push_ReplyArrivesWithTheDeadline_NotPrinted_NotAcknowledged(string verb)
    {
        using var budget = new CancellationTokenSource();
        var hub = Hub();
        hub.Replies["Push"] = _ =>
        {
            budget.Cancel();
            return new PushReply { Text = Table, PushId = 4711 };
        };
        var input = string.Equals(verb, "prompt", StringComparison.Ordinal)
            ? PromptInput("which pipe name does the agents hub serve")
            : ToolInput("Read", SourceFile);

        Assert.Equal(("", ""), await HookUnderAsync(hub, verb, input, budget.Token));
        Assert.DoesNotContain("PushAck",
            Rpcs(hub), StringComparer.Ordinal);
    }

    [Fact]
    public async Task PostTool_ReplyOverTheCallCap_NotPrinted_NotAcknowledged()
    {
        var hub = AckingHub("facts[1]{id,text,why}:\n  F-1," + new string('x', PushLimits.CharsPerCall) + ",\n");

        Assert.Equal(("", ""), await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile)));
        Assert.Equal(["Push"], Rpcs(hub));
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.Cancelled)]
    public async Task PostTool_AcknowledgementLost_ThePrintStands_Silent(StatusCode code)
    {
        var hub = AckingHub();
        hub.Replies["PushAck"] = _ => throw new RpcException(new Status(code, "gone"));

        var run = await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile));

        Assert.Equal((Table.TrimEnd('\n'), ""), (Context(run.Out, "PostToolUse"), run.Error));
    }

    /// <summary>An older hub ignores <c>acks</c>, names no push and records the facts itself.</summary>
    [Fact]
    public async Task Push_OlderHub_NamesNoPush_PrintedAsBefore_NothingAcknowledged()
    {
        var hub = Hub();

        var tool = await HookAsync(hub, "post-tool", ToolInput("Read", SourceFile));
        var prompt = await HookAsync(hub, "prompt", PromptInput("which pipe name does the agents hub serve"));

        Assert.Equal((Table.TrimEnd('\n'), ""), (Context(tool.Out, "PostToolUse"), tool.Error));
        Assert.Equal((Table.TrimEnd('\n'), ""), (Context(prompt.Out, "UserPromptSubmit"), prompt.Error));
        Assert.Equal(["Push", "Heartbeat", "Push"], Rpcs(hub));
    }

    [Fact]
    public async Task PostTool_BudgetAlreadySpent_NoCallNoOutput()
    {
        using var budget = new CancellationTokenSource();
        await budget.CancelAsync();
        var hub = Hub();

        Assert.Equal(("", ""), await HookUnderAsync(hub, "post-tool", ToolInput("Read", SourceFile), budget.Token));
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task PostTool_ReplyAtTheCallCap_Printed_OverIt_NotPrinted()
    {
        static string Rows(int rows, int length)
        {
            var head = $"facts[{rows}]{{id,text,why}}:\n";
            var body = string.Concat(Enumerable.Range(1, rows).Select(i => $"  F-{i},t,\n"));
            return head + body[..^1] + new string('x', length - head.Length - body.Length) + "\n";
        }

        var atCap = Rows(PushLimits.FactsPerCall, PushLimits.CharsPerCall);
        Assert.Equal(600, atCap.Length);

        var printed = await HookAsync(Hub(atCap), "post-tool", ToolInput("Read", SourceFile));
        var tooLong = await HookAsync(Hub(Rows(PushLimits.FactsPerCall, PushLimits.CharsPerCall + 1)), "post-tool",
            ToolInput("Read", SourceFile));
        var tooMany = await HookAsync(Hub(Rows(PushLimits.FactsPerCall + PushLimits.NoteLines + 1, 200)), "post-tool",
            ToolInput("Read", SourceFile));
        var noted = "facts[3]{id,text,why}:\n  F-1,t,\n  F-2,t,\n  F-3,t,\ncut: F-1; more: F-4 - aghub fact show <id>\n"
                    + "memory: F-8 \"The pipe is named by the hub.\" - aghub fact show <id>, aghub find \"pipe name\"\n";
        var withNotes = await HookAsync(Hub(noted), "post-tool", ToolInput("Read", SourceFile));

        Assert.Equal(atCap.TrimEnd('\n'), Context(printed.Out, "PostToolUse"));
        Assert.Equal(noted.TrimEnd('\n'), Context(withNotes.Out, "PostToolUse"));
        Assert.Equal((("", ""), ("", "")), (tooLong, tooMany));
    }

    [Fact]
    public async Task PostTool_WriteUnderMemoryDir_PingsFileChanged()
    {
        foreach (var tool in (string[])["Write", "Edit"])
        {
            var hub = Hub();

            var run = await HookAsync(hub, "post-tool", ToolInput(tool, MemoryCard));

            Assert.Equal(Table.TrimEnd('\n'), Context(run.Out, "PostToolUse"));
            Assert.Equal("", run.Error);
            Assert.Equal(["FileChanged", "Push"], Rpcs(hub));
            var ping = (FileChangedRequest)hub.Calls[0].Request;
            Assert.Equal((MemoryCard, "s-tool", FakeHub.Repo), (ping.Path, ping.Envelope.Session, ping.Envelope.Cwd));
        }
    }

    [Fact]
    public async Task PostTool_OutsideMemoryDir_NoPing()
    {
        var hub = Hub();

        await HookAsync(hub, "post-tool", ToolInput("Write", SourceFile));
        await HookAsync(hub, "post-tool", ToolInput("Read", MemoryCard));
        await HookAsync(hub, "post-tool", ToolInput("Write", Path.ChangeExtension(MemoryCard, ".json")));
        await HookAsync(hub, "post-tool", ToolInput("Write", Path.Combine(_root, "memory-notes", "card.md")));

        Assert.Equal(["Push", "Push", "Push", "Push"], Rpcs(hub));
    }

    [Fact]
    public async Task PostTool_PingNotServed_Silent_AskedOnce_ThePushGoesOn()
    {
        var hub = Hub();
        hub.Replies["FileChanged"] = _ =>
            throw new RpcException(new Status(StatusCode.Unimplemented, "FileChanged is not implemented on this hub"));

        var first = await HookAsync(hub, "post-tool", ToolInput("Write", MemoryCard));
        var second = await HookAsync(hub, "post-tool", ToolInput("Write", MemoryCard));

        Assert.Equal("", first.Error + second.Error);
        Assert.Equal(Table.TrimEnd('\n'), Context(second.Out, "PostToolUse"));
        Assert.Equal(["FileChanged", "Push", "Push"], Rpcs(hub));
    }

    [Fact]
    public async Task PostTool_PathThatIsNotAFullCleanPath_NoCall()
    {
        var hub = Hub();
        string?[] paths =
        [
            null, "", Path.Combine("src", "Pipe.cs"), SourceFile + "\0.md", SourceFile + "\n",
            Path.Combine(_root, new string('p', 2100))
        ];

        foreach (var path in paths)
            Assert.Equal(("", ""), await HookAsync(hub, "post-tool", ToolInput("Write", path)));
        Assert.Equal(("", ""),
            await HookAsync(hub, "post-tool",
                "{\"session_id\":\"s\",\"cwd\":\"c\",\"tool_name\":\"Read\",\"tool_input\":{\"file_path\":7}}"));
        Assert.Equal(("", ""),
            await HookAsync(hub, "post-tool",
                "{\"session_id\":\"s\",\"cwd\":\"c\",\"tool_name\":\"Read\",\"tool_input\":\"x\"}"));

        Assert.Empty(hub.Calls);
    }

    [Fact]
    public async Task PostTool_PathIsNormalisedBeforeItIsSent()
    {
        var hub = Hub();

        await HookAsync(hub, "post-tool",
            ToolInput("Write", Path.Combine(_root, "profile", "x", "..", "memory", ".", "card.md")));

        Assert.Equal(["FileChanged", "Push"], Rpcs(hub));
        Assert.Equal(Path.Combine(_root, "profile", "memory", "card.md"),
            ((FileChangedRequest)hub.Calls[0].Request).Path);
    }

    /// <summary>A card written through a profile junction is reported by its real path: the hub's account may not read the junction.</summary>
    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostTool_WriteThroughAJunction_PingsTheRealPath()
    {
        var hub = Hub();
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryCard)!);
        MemoryCardPathsTests.Junction(Path.Combine(_root, "second"), Path.Combine(_root, "profile"));
        var written = Path.Combine(_root, "second", "projects", "C--work", "memory", "pipe-name.md");

        await HookAsync(hub, "post-tool", ToolInput("Write", written));

        Assert.Equal(["FileChanged", "Push"], Rpcs(hub));
        Assert.Equal(MemoryCard, ((FileChangedRequest)hub.Calls[0].Request).Path, OperatingSystem.IsWindows());
        // the push keeps the path the session wrote: facts linked to that file are named by it
        Assert.Equal(written, Assert.Single(((PushRequest)hub.Calls[1].Request).Paths));
    }

    [Fact]
    public async Task PostTool_EventLongerThanTheCap_ReadAsFarAsKept()
    {
        var hub = Hub();
        var bigResponse = ToolInput("Read", SourceFile,
            response: new { file = new { content = new string('x', 2 * HookCommand.MaxInput) } });
        var fieldsAfterTheCut = "{\"pad\":\"" + new string('x', HookCommand.MaxInput) + "\"," +
                                ToolInput("Read", SourceFile)[1..];

        var kept = await HookAsync(hub, "post-tool", bigResponse);
        var cut = await HookAsync(hub, "post-tool", fieldsAfterTheCut);

        Assert.Equal(Table.TrimEnd('\n'), Context(kept.Out, "PostToolUse"));
        Assert.Equal(("", ""), cut);
        Assert.Equal(["Push"], Rpcs(hub));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("[1,2]")]
    [InlineData("{\"session_id\":\"s\",\"cwd\":\"c\",\"tool_name\":\"Read\"")]
    [InlineData(
        "{\"session_id\":\"s\",\"cwd\":\"c\",\"tool_name\":\"Read\",\"tool_input\":{\"file_path\":\"C:\\\\a.cs\"}} trailing")]
    [InlineData("{\"cwd\":\"c\",\"tool_name\":\"Read\",\"tool_input\":{\"file_path\":\"C:\\\\a.cs\"}}")]
    public async Task PostTool_MalformedStdin_NoCallNoOutput(string stdin)
    {
        var hub = Hub();

        Assert.Equal(("", ""), await HookAsync(hub, "post-tool", stdin));
        Assert.Empty(hub.Calls);
    }

}