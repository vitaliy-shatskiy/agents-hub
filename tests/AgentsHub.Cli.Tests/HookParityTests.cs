using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.TestSupport;
using Google.Protobuf;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

/// <summary>
/// The hook verbs give the same bytes (stdout, stderr, every hub request) as the goldens under <c>Fixtures\hook-parity</c>.
/// <c>AGHUB_PARITY_RECORD=&lt;dir&gt;</c> writes a run's transcripts there instead of comparing.
/// </summary>
public sealed class HookParityTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-parity-").FullName;

    public static TheoryData<string> Cases => [.. HookParityCases.Names];

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Hook_ParityCase_MatchesItsGolden(string name)
    {
        var transcript = await RunCaseAsync(name);

        if (Environment.GetEnvironmentVariable("AGHUB_PARITY_RECORD") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(Path.Combine(dir, name + ".txt"), transcript,
                TestContext.Current.CancellationToken);
            return;
        }

        Assert.Equal(await HookParityCases.GoldenAsync(name, TestContext.Current.CancellationToken), transcript);
    }

    private async Task<string> RunCaseAsync(string name)
    {
        var hub = new FakeHub();
        var (verb, stdin) = await HookParityCases.ArrangeAsync(name, hub, _root, TestContext.Current.CancellationToken);

        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new CliHost(output, error, n => hub.Env.GetValueOrDefault(n), hub.CurrentDirectory, () => hub);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(stdin));
        await HookCommand.RunAsync([verb], input, host, TestContext.Current.CancellationToken);

        return HookParityCases.Transcript(output.ToString(), error.ToString(), hub);
    }
}

/// <summary>
/// The hook parity cases (verb, event, hub replies) and the transcript a run is compared by, for the in-process and the published-exe runners.
/// </summary>
public static partial class HookParityCases
{
    public static readonly string[] Names =
    [
        "session-start-up", "session-start-down-cached", "prompt-lines", "prompt-push", "prompt-not-typed",
        "pre-tool-push",
        "pre-tool-refused", "pre-tool-unimplemented", "post-tool-memory-write", "end", "subagent-start", "unknown-verb",
        "garbage-input"
    ];

    public static async Task<(string Verb, string Stdin)> ArrangeAsync(string name, FakeHub hub, string root,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(hub);
        var local = Path.Combine(root, "local");
        hub.Env["LOCALAPPDATA"] = local;
        switch (name)
        {
            case "session-start-up":
                hub.Replies["SessionStart"] = _ => new CapsuleReply
                {
                    Text = "capsule: one\ncapsule: two\n", ProjectKey = "DM", LastSeq = 7, Goal = "ship the parity test"
                };
                return ("session-start", Event("SessionStart", new { source = "compact" }));
            case "session-start-down-cached":
                new CapsuleCache(Path.Combine(local, "AgentsHub", "capsule")).Write("DM", "cached: capsule line\n");
                new ProjectCache(Path.Combine(local, "AgentsHub", "projects.json")).Record([(FakeHub.Repo, "DM")]);
                hub.Replies["SessionStart"] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "down"));
                return ("session-start", Event("SessionStart", new { source = "startup" }));
            case "prompt-lines":
                hub.Replies["Heartbeat"] = _ => new HeartbeatReply { Lines = { "placeholder: DM-9 queued offline" } };
                return ("prompt", Event("UserPromptSubmit", new { prompt = "please fix the parser now" }));
            case "prompt-push":
                hub.Replies["Heartbeat"] = _ => new HeartbeatReply();
                hub.Replies["Push"] = _ => new PushReply
                { Text = "F-3 the parser rule\n", PushId = 12, Goal = "the parser" };
                return ("prompt",
                    Event("UserPromptSubmit",
                        new { prompt = "/goal fix DM-12 in src/Parser.cs, see F-3 and \"docs/a b.md\" now" }));
            case "prompt-not-typed":
                return ("prompt",
                    Event("UserPromptSubmit", new { prompt = "<task-notification>done</task-notification>" }));
            case "pre-tool-push":
                hub.Replies["Push"] = _ => new PushReply { Text = "F-8 never grep the tree\n", PushId = 31 };
                return ("pre-tool",
                    Event("PreToolUse",
                        new
                        {
                            tool_name = "Bash", tool_input = new { command = "grep -r x .", description = "search" }
                        }));
            case "pre-tool-refused":
                hub.Replies["Push"] = _ =>
                    throw new RpcException(new Status(StatusCode.FailedPrecondition, "session unknown"));
                return ("pre-tool",
                    Event("PreToolUse",
                        new
                        {
                            tool_name = "Read", tool_input = new { file_path = @"C:\work\sandbox\a.cs" },
                            agent_id = "ag1"
                        }));
            case "pre-tool-unimplemented":
                hub.Replies["Push"] = _ => throw new RpcException(new Status(StatusCode.Unimplemented, "old hub"));
                return ("pre-tool",
                    Event("PreToolUse", new { tool_name = "Grep", tool_input = new { pattern = "x", path = "src" } }));
            case "post-tool-memory-write":
                hub.Replies["Push"] = _ => new PushReply { Text = "F-5 cards stay short\n", PushId = 0 };
                return ("post-tool",
                    Event("PostToolUse",
                        new
                        {
                            tool_name = "Write",
                            tool_input = new { file_path = @"C:\work\sandbox\memory\card.md", content = "x" }
                        }));
            case "end":
                return ("end", Event("SessionEnd", new { reason = "exit" }));
            case "subagent-start":
                var transcript = Path.Combine(root, "parent.jsonl");
                await File.WriteAllTextAsync(transcript,
                    Dispatch("t1", "cafe-agents:reader", "Fix the pipe in src/Pipe.cs for DM-4") + "\n", ct);
                hub.Replies["Pack"] = _ => new PackReply
                { Text = "facts[1]{id,text}:\n  F-7,Run builds with nice\n", PushId = 41 };
                return ("subagent-start",
                    Event("SubagentStart",
                        new { agent_id = "a1", agent_type = "cafe-agents:reader", transcript_path = transcript }));
            case "unknown-verb":
                return ("stop", Event("Stop", new { }));
            case "garbage-input":
                return ("pre-tool", "not json at all");
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "no such case");
        }
    }

    public static string Transcript(string stdout, string stderr, FakeHub hub)
    {
        ArgumentNullException.ThrowIfNull(hub);
        var text = new StringBuilder();
        text.Append("## stdout\n").Append(stdout).Append("## stderr\n").Append(stderr).Append("## calls\n");
        foreach (var (rpc, request) in hub.Calls)
            text.Append(rpc).Append(' ').Append(JsonFormatter.Default.Format(request)).Append('\n');
        // the stale capsule names the cache file's write time, the only clock-dependent part of a run
        return CapsuleTime().Replace(text.ToString(), "capsule of <time>");
    }

    public static Task<string> GoldenAsync(string name, CancellationToken ct)
    {
        return File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "hook-parity", name + ".txt"),
            ct);
    }

    private static string Event(string eventName, object fields)
    {
        var json = JsonSerializer.SerializeToNode(fields)!.AsObject();
        json["session_id"] = "s-parity";
        json["cwd"] = FakeHub.Repo;
        json["hook_event_name"] = eventName;
        json["model"] = "claude-test";
        return json.ToJsonString();
    }

    private static string Dispatch(string id, string type, string prompt)
    {
        return JsonSerializer.Serialize(new
        {
            type = "assistant",
            timestamp = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            message = new
            {
                role = "assistant",
                content = new object[]
                {
                    new
                    {
                        type = "tool_use", id, name = "Agent",
                        input = new { description = "d", prompt, subagent_type = type }
                    }
                }
            }
        });
    }

    [GeneratedRegex(@"capsule of \d{4}-\d\d-\d\dT\d\d:\d\dZ")]
    private static partial Regex CapsuleTime();
}