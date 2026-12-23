using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using AgentsHub.Contracts.Security;
using AgentsHub.Hooks;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     <c>aghub hook post-tool</c> and the memory half of <c>hook prompt</c> as Claude Code runs them. A run that must
///     print is held to the wall-clock budget, so on a loaded machine it may end with nothing and is made again.
/// </summary>
public partial class HookTests
{
    private const string PushTable =
        "facts[2]{id,text,why}:\n  F-7,Run builds with nice,others build too\n  F-9,check: The pipe is agents-hub,\n";

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData(
        "{\"session_id\":\"s\",\"cwd\":\"C:\\\\work\",\"tool_name\":\"Read\",\"tool_input\":{\"file_path\":\"relative.cs\"}}")]
    [InlineData(
        "{\"session_id\":\"s\",\"cwd\":\"C:\\\\work\",\"tool_name\":\"Bash\",\"tool_input\":{\"command\":\"dir\"}}")]
    public async Task PostTool_NothingToDo_Exit0NoOutput(string stdin)
    {
        await using var hub = await PushHub.StartAsync(new FakeMemory());

        Assert.Equal((0, "", ""), await hub.HookAsync("post-tool", stdin));
        Assert.Empty(hub.Memory.Requests);
    }

    /// <summary>A run the budget cut prints nothing and is made again.</summary>
    private static async Task<string> PrintedAsync(PushHub hub, string verb, string stdin, string eventName)
    {
        var attempt = 1;
        while (true)
        {
            var run = await hub.HookAsync(verb, stdin);
            Assert.Equal((0, ""), (run.Exit, run.Error));
            if (run.Out.Length > 0)
                return AdditionalContext(run.Out, eventName);
            Assert.True(attempt < LoadedAttempts, "no hook run printed within its budget");
            attempt++;
        }
    }

    private static string ToolInput(string session, string cwd, string tool, string file, string response = "ok")
    {
        return JsonSerializer.Serialize(new
        {
            session_id = session, cwd, hook_event_name = "PostToolUse", tool_name = tool,
            tool_input = new { file_path = file, content = "new text" }, tool_response = new { content = response }
        });
    }

    public sealed partial class Budget
    {
        [Fact]
        public async Task PostTool_Read_PushesLinkedFacts()
        {
            await using var hub = await PushHub.StartAsync(new FakeMemory());
            var file = Path.Combine(hub.Local, "repo", "src", "Pipe.cs");

            var context = await PrintedAsync(hub, "post-tool", ToolInput("push-session", hub.Local, "Read", file),
                "PostToolUse");

            Assert.Equal(PushTable.TrimEnd('\n'), context);
            var push = Assert.IsType<PushRequest>(hub.Memory.Requests.First());
            Assert.Equal((file, "push-session", hub.Local),
                (Assert.Single(push.Paths), push.Envelope.Session, push.Envelope.Cwd));
        }

        [Fact]
        public async Task PostTool_WriteUnderMemoryDir_PingsFileChanged()
        {
            await using var hub = await PushHub.StartAsync(new FakeMemory());
            var card = Path.Combine(hub.Local, "projects", "C--work", "memory", "pipe-name.md");

            var context = await PrintedAsync(hub, "post-tool", ToolInput("ping-session", hub.Local, "Write", card),
                "PostToolUse");

            Assert.Equal(PushTable.TrimEnd('\n'), context); // the ping's answer is never printed
            var ping = hub.Memory.Requests.OfType<FileChangedRequest>().First();
            Assert.Equal((card, "ping-session"), (ping.Path, ping.Envelope.Session));
        }

        [Fact]
        public async Task PostTool_OutsideMemoryDir_NoPing()
        {
            await using var hub = await PushHub.StartAsync(new FakeMemory());

            await PrintedAsync(hub, "post-tool",
                ToolInput("ping-session", hub.Local, "Write", Path.Combine(hub.Local, "repo", "notes.md")),
                "PostToolUse");

            Assert.NotEmpty(hub.Memory.Requests.OfType<PushRequest>());
            Assert.Empty(hub.Memory.Requests.OfType<FileChangedRequest>());
        }
    }

    public sealed partial class Budget
    {
        /// <summary>A card write asks the hub twice; with no hub both fail at the connect and the run does not wait.</summary>
        [Fact]
        public async Task PostTool_HubDown_ReturnsAtOnce_Exit0()
        {
            var local = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(local);
            try
            {
                var pipeName = $"agents-hub-test-{Guid.NewGuid():N}"; // a pipe nobody serves
                var card = Path.Combine(local, "memory", "card.md");

                async Task<double> TimedAsync(string tool)
                {
                    var info = AghubRunner.Info(pipeName, local);
                    info.Arguments = "hook post-tool";
                    info.Environment.Remove("CLAUDE_CODE_SESSION_ID");
                    info.Environment.Remove("AGHUB_HOOK_TRACE");
                    var clock = Stopwatch.StartNew();
                    var run = await AghubRunner.RunAsync(info, ToolInput("down-session", local, tool, card));
                    clock.Stop();
                    Assert.Equal((0, "", ""), run);
                    return clock.Elapsed.TotalMilliseconds;
                }

                await WithinRatioOfNoOpAsync("post-tool, hub down", () => TimedAsync("Bash"),
                    async () => await TimedAsync("Write"));
            }
            finally
            {
                Directory.Delete(local, true);
            }
        }
    }

    public sealed partial class Budget
    {
        [Fact]
        public async Task PostTool_HubHangs_HookGivesUpAtItsDeadline_AndLetsGoOfItsCall()
        {
            var ct = TestContext.Current.CancellationToken;
            var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var memory = new FakeMemory
            {
                OnPush = async (_, call) =>
                {
                    try
                    {
                        await Task.Delay(Timeout.Infinite, call.CancellationToken);
                    }
                    catch (OperationCanceledException)
                    {
                        released.TrySetResult();
                        throw;
                    }

                    return new PushReply { Text = PushTable };
                }
            };
            await using var hub = await PushHub.StartAsync(memory);

            var clock = Stopwatch.StartNew();
            var run = await hub.HookAsync("post-tool",
                ToolInput("hung-session", hub.Local, "Read", Path.Combine(hub.Local, "a.cs")));
            clock.Stop();

            Assert.Equal((0, "", ""), run);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"the hook ran {clock.ElapsedMilliseconds} ms");
            // a run that reached the hub must have cancelled its call: the pipe is not held past the deadline
            if (!memory.Requests.IsEmpty)
                await released.Task.WaitAsync(TestTimeouts.Hang, ct);
        }
    }

    public sealed partial class Budget
    {
        [Fact]
        public async Task PostTool_MemorySwitchOff_Silent_Exit0_AndTheSessionStopsAsking()
        {
            await using var
                env = await CliTestEnv.CreateAsync(); // the real core; the memory features are off by default
            var input = ToolInput(env.SessionKey, env.RepoDir, "Write", Path.Combine(env.RepoDir, "memory", "card.md"));
            var markers = Path.Combine(env.LocalAppData, "AgentsHub", "hook");

            // the answer shares the hook's budget, so on a loaded machine a run may end before it; every run is silent all the same
            var marked = false;
            for (var attempt = 0; attempt < 5 && !marked; attempt++)
            {
                Assert.Equal((0, "", ""), await env.HookAsync("post-tool", input));
                marked = Directory.Exists(markers) && Directory.GetFiles(markers, "*.push-off").Length == 1 &&
                         Directory.GetFiles(markers, "*.ping-off").Length == 1;
            }

            Assert.True(marked, "no hook run recorded that the hub serves neither push nor the ping");
            Assert.Equal((0, "", ""), await env.HookAsync("post-tool", input));
            Assert.Equal((0, "", ""), await env.HookAsync("prompt", PromptInput(env.SessionKey, env.RepoDir)));
        }

        /// <summary>The hub is told a push was printed only after the print, and only by a run that printed.</summary>
        [Fact]
        public async Task Push_Printed_IsAcknowledgedAfterThePrint_CutByTheBudget_Never()
        {
            var hang = false;
            var memory = new FakeMemory
            {
                OnPush = async (_, call) =>
                {
                    if (Volatile.Read(ref hang))
                        await Task.Delay(Timeout.Infinite, call.CancellationToken);
                    return new PushReply { Text = PushTable, PushId = 4711 };
                }
            };
            await using var hub = await PushHub.StartAsync(memory);
            var input = JsonSerializer.Serialize(new
            {
                session_id = "ack-session", cwd = hub.Local, hook_event_name = "UserPromptSubmit",
                prompt = "Which pipe name does the hub serve?"
            });

            Assert.Equal(PushTable.TrimEnd('\n'), await PrintedAsync(hub, "prompt", input, "UserPromptSubmit"));

            // the acknowledgement shares the run's budget: a run that printed at its very end may have lost it, so it is awaited by retry
            var attempt = 1;
            while (!memory.Requests.OfType<PushAckRequest>().Any())
            {
                Assert.True(attempt < 5, "no hook run acknowledged the push it printed");
                await PrintedAsync(hub, "prompt", input, "UserPromptSubmit");
                attempt++;
            }

            var ack = memory.Requests.OfType<PushAckRequest>().First();
            Assert.Equal((4711L, "ack-session"), (ack.PushId, ack.Envelope.Session));
            Assert.All(memory.Requests.OfType<PushRequest>(), p => Assert.True(p.Acks));

            // a push the budget cuts prints nothing and acknowledges nothing
            Volatile.Write(ref hang, true);
            var acks = memory.Requests.OfType<PushAckRequest>().Count();
            Assert.Equal((0, "", ""),
                await hub.HookAsync("post-tool",
                    ToolInput("ack-session", hub.Local, "Read", Path.Combine(hub.Local, "a.cs"))));
            Assert.Equal(acks, memory.Requests.OfType<PushAckRequest>().Count());
        }

        [Fact]
        public async Task Prompt_StartsTurn_AddsWordFacts()
        {
            await using var hub = await PushHub.StartAsync(new FakeMemory());
            var input = JsonSerializer.Serialize(new
            {
                session_id = "word-session", cwd = hub.Local, hook_event_name = "UserPromptSubmit",
                prompt = "Which pipe name does the hub serve?"
            });

            var context = await PrintedAsync(hub, "prompt", input, "UserPromptSubmit");

            Assert.Equal(PushTable.TrimEnd('\n'), context);
            var push = Assert.IsType<PushRequest>(hub.Memory.Requests
                .First()); // one call starts the turn and carries the words
            Assert.Equal(("word-session", true), (push.Envelope.Session, push.StartsTurn));
            Assert.Equal(["Which", "pipe", "name", "does", "serve"], push.Words);
            Assert.Equal("Which pipe name does the hub serve?", push.Prompt); // the query of the push by meaning
        }

        [Theory]
        [InlineData(
            "<task-notification>\n<status>completed</status>\n<result>Which pipe name does the hub serve?</result>\n</task-notification>")]
        [InlineData("<cross-session-message from=\"peer\">Which pipe name does the hub serve?</cross-session-message>")]
        public async Task Prompt_NotTyped_Exit0_NoContext_NoPush(string prompt)
        {
            await using var hub = await PushHub.StartAsync(new FakeMemory());

            string Input(string session, string text)
            {
                return JsonSerializer.Serialize(new
                {
                    session_id = session, cwd = hub.Local, hook_event_name = "UserPromptSubmit", prompt = text
                });
            }

            async Task TypedAsync(string session)
            {
                var attempt = 1;
                while (hub.Heartbeats.All(h => !string.Equals(h.Envelope.Session, session, StringComparison.Ordinal)))
                {
                    Assert.True(attempt <= 5, $"no typed prompt of {session} reached the hub within its budget");
                    var typed = await hub.HookAsync("prompt", Input(session, "Which pipe name does the hub serve?"));
                    Assert.Equal((0, ""), (typed.Exit, typed.Error));
                    attempt++;
                }
            }

            // control first: it warms the machine up and proves the same hub answers a typed prompt within the budget, so the silence
            // below is the gate, not a cut run
            await TypedAsync("typed-before");
            for (var run = 0; run < 3; run++)
                Assert.Equal((0, "", ""), await hub.HookAsync("prompt", Input("untyped-session", prompt)));
            // a Heartbeat the hub records after its client exited gets the time of a whole typed run to arrive
            await TypedAsync("typed-after");

            Assert.DoesNotContain(hub.Heartbeats, h => string.Equals(h.Envelope.Session, "untyped-session", StringComparison.Ordinal));
            Assert.DoesNotContain(hub.Memory.Requests.OfType<PushRequest>(),
                p => string.Equals(p.Envelope.Session, "untyped-session", StringComparison.Ordinal));
        }

        [Fact]
        public async Task PostTool_EventOfTwoMegabytes_StillPushes()
        {
            await using var hub = await PushHub.StartAsync(new FakeMemory());
            var input = ToolInput("big-session", hub.Local, "Read", Path.Combine(hub.Local, "big.txt"),
                new string('x', 2 * 1024 * 1024));

            Assert.Equal(PushTable.TrimEnd('\n'), await PrintedAsync(hub, "post-tool", input, "PostToolUse"));
        }
    }

    /// <summary>A hub on its own pipe serving <see cref="FakeMemory" />, with a temp <c>LOCALAPPDATA</c>.</summary>
    private sealed class PushHub : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly string _pipeName = $"agents-hub-test-{Guid.NewGuid():N}";
        private readonly PlaceholderHub _placeholders = new();
        private int _connections;

        private PushHub(FakeMemory memory)
        {
            Memory = memory;
            Local = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Local);
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            // owned as the hub owns its pipe, or the client would refuse it as an impostor
            var security = OperatingSystem.IsWindows()
                ? new WindowsTransportSecurity().CreatePipeSecurity()
                : throw new PlatformNotSupportedException();
            builder.WebHost.UseNamedPipes(o =>
            {
                o.CurrentUserOnly = false;
                o.PipeSecurity = security;
            });
            builder.WebHost.ConfigureKestrel(k => k.ListenNamedPipe(_pipeName, l =>
            {
                l.Protocols = HttpProtocols.Http2;
                l.Use(next => connection =>
                {
                    Interlocked.Increment(ref _connections);
                    return next(connection);
                });
            }));
            builder.Services.AddGrpc();
            builder.Services.AddSingleton(memory);
            builder.Services.AddSingleton(_placeholders);
            _app = builder.Build();
            _app.MapGrpcService<FakeMemory>();
            _app.MapGrpcService<PlaceholderHub>();
        }

        public FakeMemory Memory { get; }

        public IEnumerable<HeartbeatRequest> Heartbeats => _placeholders.Requests;

        public string Local { get; }

        /// <summary>How many connections the pipe has accepted.</summary>
        public int Connections => Volatile.Read(ref _connections);

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync(CancellationToken.None);
            await _app.DisposeAsync();
            Directory.Delete(Local, true);
        }

        /// <summary>By the run's own trace line: an accept counted here may trail the run's exit.</summary>
        public static bool Connected((int Exit, string Out, string Error) run)
        {
            var trace = Assert.Single(run.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Contains("trace (ms since process start):", trace, StringComparison.Ordinal);
            return trace.Contains(" connect=", StringComparison.Ordinal);
        }

        public static async Task<PushHub> StartAsync(FakeMemory memory)
        {
            var hub = new PushHub(memory);
            await hub._app.StartAsync(TestContext.Current.CancellationToken);
            return hub;
        }

        /// <summary><paramref name="trace" /> ends the run with the trace line on stderr.</summary>
        public async Task<(int Exit, string Out, string Error)> HookAsync(string verb, string stdin, bool trace = false)
        {
            var info = AghubRunner.Info(_pipeName, Local);
            info.Arguments = $"hook {verb}";
            info.Environment.Remove("CLAUDE_CODE_SESSION_ID");
            if (trace)
                info.Environment[HookTrace.Variable] = "1";
            else
                info.Environment.Remove(HookTrace.Variable);
            return await AghubRunner.RunAsync(info, stdin);
        }
    }

    /// <summary>Records every request; <c>Push</c> does <see cref="OnPush" /> (by default answers <see cref="PushTable" />).</summary>
    private sealed class FakeMemory : HubMemory.HubMemoryBase
    {
        public ConcurrentQueue<IMessage> Requests { get; } = new();

        public Func<PushRequest, ServerCallContext, Task<PushReply>> OnPush { get; init; } =
            (_, _) => Task.FromResult(new PushReply { Text = PushTable });

        public override Task<NextTurnReply> NextTurn(NextTurnRequest request, ServerCallContext context)
        {
            Requests.Enqueue(request);
            return Task.FromResult(new NextTurnReply { Turn = 1 });
        }

        public override Task<PushReply> Push(PushRequest request, ServerCallContext context)
        {
            Requests.Enqueue(request);
            return OnPush(request, context);
        }

        public override Task<PackReply> Pack(PackRequest request, ServerCallContext context)
        {
            Requests.Enqueue(request);
            return Task.FromResult(new PackReply
            { Text = "facts[1]{id,class,text,why}:\n  F-7,personal,Run builds with nice,\n", PushId = 3 });
        }

        public override Task<PushAckReply> PushAck(PushAckRequest request, ServerCallContext context)
        {
            Requests.Enqueue(request);
            return Task.FromResult(new PushAckReply());
        }

        public override Task<FileChangedReply> FileChanged(FileChangedRequest request, ServerCallContext context)
        {
            Requests.Enqueue(request);
            return Task.FromResult(new FileChangedReply());
        }
    }

    /// <summary>Records and answers <c>Heartbeat</c>: the session has no placeholder line to hear.</summary>
    private sealed class PlaceholderHub : Hub.HubBase
    {
        public ConcurrentQueue<HeartbeatRequest> Requests { get; } = new();

        public override Task<HeartbeatReply> Heartbeat(HeartbeatRequest request, ServerCallContext context)
        {
            Requests.Enqueue(request);
            return Task.FromResult(new HeartbeatReply());
        }
    }
}
