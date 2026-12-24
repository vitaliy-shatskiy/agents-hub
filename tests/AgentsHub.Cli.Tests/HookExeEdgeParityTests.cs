using System.Runtime.Versioning;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentsHub.TestSupport;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

/// <summary>
/// Byte goldens of the NativeAOT aghub-hook.exe's edge cases, under <c>Fixtures\hook-parity-edge</c>, recorded from the exe.
/// <c>AGHUB_PARITY_RECORD=&lt;dir&gt;</c> writes a run's transcripts there and fails every case.
/// </summary>
[SupportedOSPlatform("windows")]
[Collection(HookExeRunsAlone.Name)]
[Trait("Category", "Integration")]
public sealed partial class HookExeEdgeParityTests : IDisposable
{
    private const string RecordVariable = "AGHUB_PARITY_RECORD";

    private static readonly JsonSerializerOptions RawUtf8 = new()
    { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-hookedge-").FullName;

    public static TheoryData<string> Cases =>
    [
        "session-start-down-nocache", "session-start-refused", "session-start-capsule-cut", "prompt-heartbeat-notfound",
        "prompt-unicode-escaping", "prompt-push-too-big", "pre-tool-cut-event", "prompt-cut-not-typed",
        "post-tool-read-goal",
        "subagent-start-no-transcript", "pre-tool-agent-governed", "prompt-raw-utf8", "prompt-raw-cut-multibyte"
    ];

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HookExe_SameBytesAsTheDotnetExe(string name)
    {
        var ct = TestContext.Current.CancellationToken;
        var hub = new FakeHub();
        var (verb, stdin) = Arrange(name, hub, _root);
        await using var pipe = await PipeHub.StartAsync(hub, ct);
        await HookExeParityTests.WarmAsync(pipe, hub);

        // budget off: a loaded machine can run past 300 ms and the exe cuts the output, which is no parity break; the cut is tested by HookExeDeadlineTests
        var env = HookExeProcess.Env(hub, pipe.PipeName);
        env["AGHUB_HOOK_TEST_NO_BUDGET"] = "1";
        var r = await HookExeProcess.RunAsync([verb], stdin, env, _root);

        Assert.Equal((0, false), (r.ExitCode, r.Killed));
        var transcript = HookParityCases.Transcript(r.Stdout, r.Stderr, hub);
        if (Environment.GetEnvironmentVariable(RecordVariable) is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(Path.Combine(dir, name + ".txt"), transcript, ct);
            Assert.Fail($"recorded {name}.txt into {dir}, nothing compared: unset {RecordVariable} to judge the exe");
        }

        var golden =
            await File.ReadAllTextAsync(
                Path.Combine(AppContext.BaseDirectory, "Fixtures", "hook-parity-edge", name + ".txt"), ct);
        Assert.Equal(golden, transcript);
    }

    /// <summary>With the budget off, an untyped turn waits for its acknowledgement as long as the budget allows, so a hub answering after 1 s is still heard.</summary>
    [Fact]
    public async Task HookExe_NotTypedAck_SlowHubWithoutBudget_ReplyAwaited()
    {
        var ct = TestContext.Current.CancellationToken;
        var hub = new FakeHub();
        hub.Env["LOCALAPPDATA"] = Path.Combine(_root, "local");
        hub.Delays["PushAck"] = TimeSpan.FromSeconds(1); // far inside the moved cap, far outside 300 ms
        await using var pipe = await PipeHub.StartAsync(hub, ct);
        await HookExeParityTests.WarmAsync(pipe, hub);
        var env = HookExeProcess.Env(hub, pipe.PipeName);
        env["AGHUB_HOOK_TEST_NO_BUDGET"] = "1";

        var r = await HookExeProcess.RunAsync(["prompt"],
            Event("UserPromptSubmit", new { prompt = "<task-notification>done</task-notification>" }), env, _root);

        Assert.Equal((0, false, "", ""), (r.ExitCode, r.Killed, r.Stdout, r.Stderr));
        Assert.Equal(["PushAck"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
        Assert.Equal(["PushAck"], hub.Answered, StringComparer.Ordinal);
    }

    private static (string Verb, string Stdin) Arrange(string name, FakeHub hub, string root)
    {
        hub.Env["LOCALAPPDATA"] = Path.Combine(root, "local");
        switch (name)
        {
            case "session-start-down-nocache":
                hub.Replies["SessionStart"] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "down"));
                return ("session-start", Event("SessionStart", new { source = "startup" }));
            case "session-start-refused":
                hub.Replies["SessionStart"] = _ =>
                    throw new RpcException(new Status(StatusCode.PermissionDenied, "not\r\nyours"));
                return ("session-start", Event("SessionStart", new { source = "resume" }));
            case "session-start-capsule-cut":
                hub.Replies["SessionStart"] = _ => new CapsuleReply
                {
                    Text = string.Concat(Enumerable.Range(0, 80).Select(i => $"line {i:00} {new string('x', 40)}\n")),
                    ProjectKey = "DM", LastSeq = 3,
                    Goal = "a goal\twith\ncontrol chars"
                };
                return ("session-start", Event("SessionStart", new { source = "compact" }));
            case "prompt-heartbeat-notfound":
                var beats = 0;
                hub.Replies["Heartbeat"] = _ =>
                    ++beats == 1
                        ? throw new RpcException(new Status(StatusCode.NotFound, "who"))
                        : new HeartbeatReply();
                hub.Replies["SessionStart"] = _ => new CapsuleReply
                { Text = "never printed\n", ProjectKey = "DM", LastSeq = 1 };
                hub.Replies["Push"] = _ => new PushReply { Text = "F-1 one\n", PushId = 5 };
                return ("prompt",
                    Event("UserPromptSubmit", new { prompt = "check the AG-12 port of src\\Hooks\\x.cs please" }));
            case "prompt-unicode-escaping":
                hub.Replies["Heartbeat"] = _ => new HeartbeatReply();
                hub.Replies["Push"] = _ => new PushReply
                {
                    Text =
                        "F-2 \"quoted\" <tag> & 'apos' + `tick` caf\u00e9 \u2014 \U0001F600 back\\slash\ttab\u007f\n",
                    PushId = 9,
                    Goal = "  \u00fcber   goal \u0001 "
                };
                return ("prompt",
                    Event("UserPromptSubmit",
                        new
                        {
                            prompt =
                                "\u00dcberpr\u00fcfung der Stra\u00dfe caf\u00e9s \U0001D400bcd F-77 \u00abDM-3\u00bb"
                        }));
            case "prompt-push-too-big":
                hub.Replies["Heartbeat"] = _ => new HeartbeatReply();
                hub.Replies["Push"] = _ => new PushReply { Text = new string('y', 601), PushId = 4 };
                return ("prompt", Event("UserPromptSubmit", new { prompt = "two words" }));
            case "pre-tool-cut-event":
                hub.Replies["Push"] = _ => new PushReply { Text = "F-8 x\n", PushId = 31 };
                return ("pre-tool",
                    Event("PreToolUse",
                        new
                        {
                            tool_name = "Write",
                            tool_input = new { file_path = @"C:\a.txt", content = new string('z', 300 * 1024) }
                        }));
            case "prompt-cut-not-typed":
                return ("prompt",
                    Event("UserPromptSubmit", new { prompt = "<task-notification>" + new string('n', 300 * 1024) }));
            case "post-tool-read-goal":
                hub.Replies["Push"] = _ => new PushReply { Text = "F-6 read me\n", PushId = 2, Goal = "the goal" };
                return ("post-tool",
                    Event("PostToolUse",
                        new
                        {
                            tool_name = "Read", tool_input = new { file_path = @"C:\work\sandbox\memory\..\src\b.md" }
                        }));
            case "subagent-start-no-transcript":
                return ("subagent-start",
                    Event("SubagentStart",
                        new
                        {
                            agent_id = "a2", agent_type = "x", transcript_path = Path.Combine(root, "missing.jsonl")
                        }));
            case "pre-tool-agent-governed":
                hub.Replies["Push"] = _ => throw new RpcException(new Status(StatusCode.Unimplemented, "off"));
                return ("pre-tool", Event("PreToolUse", new
                {
                    tool_name = "Agent",
                    tool_input = new
                    { description = "d", prompt = new string('p', 4100), subagent_type = "cafe-agents:reader" },
                    agent_id = "ag9"
                }));
            case "prompt-raw-utf8":
                // Claude Code writes raw UTF-8 (JSON.stringify), never \uXXXX: Ukrainian letters, a dash, an emoji, a math letter
                hub.Replies["Heartbeat"] = _ => new HeartbeatReply();
                hub.Replies["Push"] = _ => new PushReply { Text = "F-3 raw\n", PushId = 11 };
                return ("prompt",
                    RawEvent("UserPromptSubmit",
                        "Перевір, будь ласка, порт AG-12: ґанок, їжак, єнот — готово? \U0001F642 ✅ \U0001D400 F-77 «DM-3»"));
            case "prompt-raw-cut-multibyte":
                hub.Replies["Heartbeat"] = _ => new HeartbeatReply();
                hub.Replies["Push"] = _ => new PushReply { Text = "F-4 cut\n", PushId = 12 };
                return ("prompt", RawCutEvent("UserPromptSubmit"));
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "no such case");
        }
    }

    private static string Event(string eventName, object fields)
    {
        var json = Head(eventName);
        foreach (var (key, value) in
                 JsonSerializer.SerializeToNode(fields)!.AsObject())
            json[key] = value?.DeepClone();
        return json.ToJsonString();
    }

    /// <summary>The fields the hooks read first, as Claude Code writes them: a cut event keeps them.</summary>
    private static JsonObject Head(string eventName)
    {
        return new JsonObject
        {
            ["session_id"] = "s-port", ["cwd"] = FakeHub.Repo, ["hook_event_name"] = eventName,
            ["model"] = "claude-test"
        };
    }

    /// <summary>
    ///     An event whose <c>prompt</c> is raw UTF-8 as Claude Code sends it. The relaxed encoder keeps the BMP raw but still
    ///     writes a
    ///     surrogate pair as two escapes; they are joined back into the character.
    /// </summary>
    private static string RawEvent(string eventName, string prompt)
    {
        var json = Head(eventName);
        json["prompt"] = prompt;
        var raw = EscapedPair().Replace(json.ToJsonString(RawUtf8), m => char.ConvertFromUtf32(char.ConvertToUtf32(
            (char)Convert.ToInt32(m.Groups["high"].Value, 16), (char)Convert.ToInt32(m.Groups["low"].Value, 16))));
        Assert.DoesNotContain("\\u", raw, StringComparison.Ordinal);
        return raw;
    }

    [GeneratedRegex(@"\\u(?<high>D[89AB][0-9A-F]{2})\\u(?<low>D[C-F][0-9A-F]{2})",
        RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex EscapedPair();

    /// <summary>
    ///     About 300 KB of raw UTF-8 whose cuts land inside characters: the first 24000 bytes the hook decodes of a cut prompt
    ///     end two
    ///     bytes into an emoji (one two-byte letter, then four-byte emojis), its first 4000 UTF-16 units end inside a
    ///     surrogate pair, and the
    ///     256 KB the hook reads end two bytes into a later emoji (the ASCII run before them is sized for it).
    /// </summary>
    private static string RawCutEvent(string eventName)
    {
        const string Mark = "PROMPT-MARK";
        const int Read = 256 * 1024;
        var head = RawEvent(eventName, Mark);
        var at = Encoding.UTF8.GetByteCount(head.AsSpan(0, head.IndexOf(Mark, StringComparison.Ordinal)));
        var window = "ї" + string.Concat(Enumerable.Repeat("\U0001F642", 7000));
        var rest = Read - at - Encoding.UTF8.GetByteCount(window);
        var shift = (rest % 4 + 2) % 4;
        Assert.Equal(2, (rest - shift) % 4);
        var prompt = window + new string('a', shift) + string.Concat(Enumerable.Repeat("\U0001F642", 70000)) +
                     " і кінець";
        return head.Replace(Mark, prompt, StringComparison.Ordinal);
    }
}