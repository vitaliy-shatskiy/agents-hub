using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Contracts.Security;
using AgentsHub.Hooks;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Runs held to the hook's wall-clock budget run alone; the other hook tests run in parallel.</summary>
[CollectionDefinition(nameof(HookTiming), DisableParallelization = true)]
public sealed class HookTiming;

/// <summary>The hooks run as Claude Code runs them: event JSON on stdin, exit 0 whatever happens.</summary>
public partial class HookTests
{
    /// <summary>A loaded machine may spend the budget before the connect in several runs in a row.</summary>
    private const int LoadedAttempts = 20;

    [Fact]
    public async Task SessionStart_AcknowledgesTheCapsuleItPrinted()
    {
        await using var env = await CliTestEnv.CreateAsync();
        Assert.Equal(0, (await env.AghubAsync("add --title \"delivered task\"")).ExitCode);
        var input = StartInput($"hook-session-{Guid.NewGuid():N}", env.RepoDir);

        // the hook's code with no budget, so a loaded machine cannot cut the print or the ack
        var run = await UnhurriedRunAsync(env, "session-start", input);

        Assert.Equal("", run.Error);
        Assert.Contains("delivered task", AdditionalContext(run.Out, "SessionStart"));
        Assert.DoesNotContain("changed[", (await env.AghubAsync("capsule")).Stdout, StringComparison.Ordinal);
    }

    /// <summary>The hook's code in this process with no budget: what a run prints and sends when it is not cut short.</summary>
    private static async Task<(string Out, string Error)> UnhurriedRunAsync(CliTestEnv env, string verb, string stdin)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("the hub is reached over a Windows named pipe");
        await using var output = new StringWriter { NewLine = "\n" };
        await using var error = new StringWriter { NewLine = "\n" };
        Dictionary<string, string?> set = new(StringComparer.OrdinalIgnoreCase)
        {
            ["AGHUB_PIPE"] = env.PipeName, ["LOCALAPPDATA"] = env.LocalAppData,
            ["AGHUB_QUEUE_DIR"] = null, ["CLAUDE_CONFIG_DIR"] = null, ["CLAUDE_CODE_SESSION_ID"] = null,
            ["AGHUB_HOOK_TRACE"] = null
        };
        using var hub = new HubClient(env.PipeName, new WindowsTransportSecurity(pipeName: env.PipeName), error);
        var host = new HookHost(output, error,
            name => set.TryGetValue(name, out var v) ? v : Environment.GetEnvironmentVariable(name), hub.Invoker);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(stdin));
        await HookCommand.RunAsync([verb], input, host, CancellationToken.None);
        return (output.ToString(), error.ToString());
    }

    [Fact]
    public async Task SessionStart_HubDown_NoCache_PrintsNothingExit0()
    {
        await using var env = await CliTestEnv.CreateAsync();
        await env.StopHubAsync();

        var run = await env.HookAsync("session-start", StartInput(env.SessionKey, env.RepoDir));

        Assert.Equal((0, "", ""), run);
    }

    [Fact]
    public async Task Prompt_NeverStartedSession_RegistersIt_Exit0Quiet()
    {
        await using var env = await CliTestEnv.CreateAsync();

        // a lost SessionStart does not silence the session: the prompt registers it
        var run = await env.HookAsync("prompt", PromptInput($"never-started-{Guid.NewGuid():N}", env.RepoDir));

        Assert.Equal((0, "", ""), run);
    }

    [Fact]
    public async Task End_EndsTheSession_PrintsNothingExit0()
    {
        await using var env = await CliTestEnv.CreateAsync();
        var session =
            Guid.NewGuid()
                .ToString("D"); // a session id: its end releases its claims, the hub's visible mark of the end
        await env.StartSessionAsync(session);
        Assert.Equal(0, (await env.AghubAsync("add --title \"held task\"")).ExitCode);
        var claim = AghubRunner.Info(env.PipeName, env.LocalAppData);
        claim.Arguments = $"claim DM-1 --cwd \"{env.RepoDir}\"";
        claim.Environment["CLAUDE_CODE_SESSION_ID"] = session;
        claim.Environment["AI_AGENT"] = "e2e-agent";
        Assert.Equal(0, (await AghubRunner.RunAsync(claim)).Exit);

        // the hook's code with no budget: a run of aghub.exe cut before its connect also prints nothing, so only the hub shows the end
        var run = await UnhurriedRunAsync(env, "end", JsonSerializer.Serialize(new
        {
            session_id = session, cwd = env.RepoDir, hook_event_name = "SessionEnd", reason = "other"
        }));

        Assert.Equal(("", ""), run); // a refused SessionEnd would leave one stderr line
        var shown = (await env.AghubAsync("show DM-1")).Stdout;
        Assert.DoesNotContain("claimed_by:", shown, StringComparison.Ordinal);
        Assert.Contains($"claim released: session {session} ended", shown, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("session-start", "not json")]
    [InlineData("session-start", "")]
    [InlineData("prompt", "{\"cwd\":\"C:\\\\work\"}")]
    [InlineData("end", "[1,2]")]
    public async Task MalformedStdin_Exit0NoOutput(string verb, string stdin)
    {
        await using var env = await CliTestEnv.CreateAsync();

        var run = await env.HookAsync(verb, stdin);

        Assert.Equal((0, "", ""), run);
    }

    /// <summary>A run the budget cut before its print must still exit 0 with only its trace line, and is made again.</summary>
    private static async Task<(int ExitCode, string Stdout, string Stderr)> PrintedRunAsync(CliTestEnv env,
        string stdin, bool trace = false)
    {
        for (var attempt = 1; ; attempt++)
        {
            var run = await env.HookAsync("session-start", stdin, trace);
            if (run.Stdout.Length > 0)
                return run;
            Assert.Equal(0, run.ExitCode);
            Assert.True(run.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length <= (trace ? 1 : 0),
                run.Stderr);
            Assert.True(attempt < LoadedAttempts, "no hook run printed within its budget");
        }
    }

    /// <summary>The ack shares the hook's budget: a run that ended before sending it must be clean, and is made again.</summary>
    private static async Task<((int Exit, string Out, string Error) Run, TimeSpan Elapsed)> RunWithAckAsync(
        Func<ServerCallContext, Task> ack)
    {
        var ct = TestContext.Current.CancellationToken;
        var pipeName = $"agents-hub-test-{Guid.NewGuid():N}";
        var local = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(local);
        var hub = new AckFaultHub(ack);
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
        builder.WebHost.ConfigureKestrel(k => k.ListenNamedPipe(pipeName, l => l.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(hub);
        await using var app = builder.Build();
        app.MapGrpcService<AckFaultHub>();
        await app.StartAsync(ct);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                var info = AghubRunner.Info(pipeName, local);
                info.Arguments = "hook session-start";
                info.Environment.Remove("CLAUDE_CODE_SESSION_ID");
                var clock = Stopwatch.StartNew();
                var run = await AghubRunner.RunAsync(info, StartInput("ack-session", local));
                clock.Stop();
                if (hub.AckCalls > 0)
                    return (run, clock.Elapsed);
                Assert.Equal((0, ""), (run.Exit, run.Error));
                Assert.True(attempt < LoadedAttempts, "no hook run reached AckCapsule");
            }
        }
        finally
        {
            await app.StopAsync(CancellationToken.None);
            Directory.Delete(local, true);
        }
    }

    private static string StartInput(string session, string cwd)
    {
        return JsonSerializer.Serialize(new
        {
            session_id = session, cwd, hook_event_name = "SessionStart", source = "startup", model = "test-model"
        });
    }

    private static string PromptInput(string session, string cwd)
    {
        return JsonSerializer.Serialize(new
        {
            session_id = session, cwd, hook_event_name = "UserPromptSubmit", prompt = "go on"
        });
    }

    private static string CachePath(CliTestEnv env, string projectKey)
    {
        return Path.Combine(env.LocalAppData, "AgentsHub", "capsule", projectKey + ".txt");
    }

    /// <summary>The <c>additionalContext</c> of the hook output.</summary>
    private static string AdditionalContext(string stdout, string eventName)
    {
        using var doc = JsonDocument.Parse(stdout);
        var output = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal(eventName, output.GetProperty("hookEventName").GetString());
        return output.GetProperty("additionalContext").GetString() ?? "";
    }

    /// <summary>
    ///     Runs that must print or end within the budget run alone (<see cref="HookTiming" />): this assembly's own load spends
    ///     it.
    /// </summary>
    [Collection(nameof(HookTiming))]
    [SuppressMessage("Design", "CA1034",
        Justification = "xUnit runs public test classes only; nested to share the hook helpers of HookTests")]
    public sealed partial class Budget
    {
        [Fact]
        public async Task SessionStart_PrintsCapsuleJson_AndCaches()
        {
            await using var env = await CliTestEnv.CreateAsync(); // hub + project DM at env.RepoDir
            Assert.Equal(0, (await env.AghubAsync("add --title \"hooked task\"")).ExitCode);
            var session = $"hook-session-{Guid.NewGuid():N}";

            var run = await PrintedRunAsync(env, StartInput(session, env.RepoDir));

            Assert.Equal((0, ""), (run.ExitCode, run.Stderr));
            var capsule = AdditionalContext(run.Stdout, "SessionStart");
            Assert.Contains("hooked task", capsule);
            Assert.Equal(capsule,
                await File.ReadAllTextAsync(CachePath(env, "DM"), TestContext.Current.CancellationToken));
            Assert.Empty(
                await env.HeartbeatLinesAsync(session)); // registered by the hook: an unknown session is refused
        }
    }

    public sealed partial class Budget
    {
        [Fact(Explicit = true)]
        public async Task SessionStart_Trace_AddsOneStderrLineWithTheTimePoints()
        {
            await using var env = await CliTestEnv.CreateAsync();
            Assert.Equal(0, (await env.AghubAsync("add --title \"traced task\"")).ExitCode);

            var run = await PrintedRunAsync(env, StartInput($"hook-session-{Guid.NewGuid():N}", env.RepoDir), true);

            Assert.Equal(0, run.ExitCode);
            Assert.Contains("traced task", AdditionalContext(run.Stdout, "SessionStart"));
            // the ack shares the budget: its rpc point is there only when it was answered in time
            Assert.Matches(
                @"^aghub hook session-start: trace \(ms since process start\): main=\d+ input=\d+ git=\d+ connect=\d+ rpc=\d+ swap=\d+ print=\d+ (rpc=\d+ )?end=\d+\n\z",
                run.Stderr);
        }

        [Fact(Explicit = true)]
        public async Task SessionStart_CapsuleNeverDelivered_ItsChangesStayUnseen()
        {
            await using var env = await CliTestEnv.CreateAsync();
            Assert.Equal(0, (await env.AghubAsync("add --title \"undelivered task\"")).ExitCode);

            // a hook that gave up at its deadline: the rpc ran, nobody printed its capsule
            var lost = await env.StartSessionAsync($"hook-session-{Guid.NewGuid():N}");

            Assert.Contains("undelivered task", lost.Text);
            var input = StartInput($"hook-session-{Guid.NewGuid():N}", env.RepoDir);
            // a run that spent its budget before the connect prints nothing and caches no capsule; another is made
            for (var attempt = 1; ; attempt++)
            {
                var run = await env.HookAsync("session-start", input);
                Assert.Equal((0, ""), (run.ExitCode, run.Stderr));
                if (run.Stdout.Length > 0)
                {
                    Assert.Contains("undelivered task", AdditionalContext(run.Stdout, "SessionStart"));
                    return;
                }

                Assert.True(attempt < LoadedAttempts, "no hook run reached the hub");
            }
        }
    }

    public sealed partial class Budget
    {
        [Fact]
        public async Task SessionStart_HubDown_PrintsStaleCache()
        {
            await using var env = await CliTestEnv.CreateAsync();
            var input = StartInput(env.SessionKey, env.RepoDir);
            var fresh = AdditionalContext((await PrintedRunAsync(env, input)).Stdout, "SessionStart");
            await env.StopHubAsync();

            var run = await PrintedRunAsync(env, input);

            Assert.Equal((0, ""), (run.ExitCode, run.Stderr));
            var lines = AdditionalContext(run.Stdout, "SessionStart").Split('\n', 2);
            Assert.Matches(@"^stale: hub unavailable, capsule of \d{4}-\d{2}-\d{2}T\d{2}:\d{2}Z$", lines[0]);
            Assert.Equal(fresh, lines[1]);
        }

        [Fact]
        public async Task SessionStart_HubDown_CachedCapsuleAtTheFullCap_StaleOutputStaysWithinIt()
        {
            await using var env = await CliTestEnv.CreateAsync();
            var input = StartInput(env.SessionKey, env.RepoDir);
            await PrintedRunAsync(env, input); // caches the project of the directory
            var full = string.Concat(Enumerable.Range(0, 40)
                .Select(i => $"  row {i:D2} {new string('x', 40)}\n")); // 40 lines of 50
            await File.WriteAllTextAsync(CachePath(env, "DM"), full, TestContext.Current.CancellationToken);
            await env.StopHubAsync();

            var stale = AdditionalContext((await PrintedRunAsync(env, input)).Stdout, "SessionStart");

            Assert.True(stale.Length <= CapsuleLimits.Cap, $"stale capsule is {stale.Length} characters");
            var lines = stale.Split('\n', 2);
            Assert.StartsWith("stale: ", lines[0]);
            Assert.StartsWith(lines[1], full);
            Assert.EndsWith("\n", lines[1]); // whole lines only
        }
    }

    public sealed partial class Budget
    {
        [Fact]
        public async Task Prompt_PushesPlaceholderLineOnce()
        {
            await using var env = await CliTestEnv.CreateAsync();
            await env.StopHubAsync();
            var add = await env.AghubAsync(
                "add --title \"offline task\""); // queued under env.SessionKey with a placeholder id
            var placeholder = Regex.Match(add.Stdout, @"DM-\?[a-z2-7]{6}").Value;
            await env.StartHubAsync(); // replays the queue
            var input = PromptInput(env.SessionKey, env.RepoDir);

            var first = await env.HookAsync("prompt", input);
            var second = await env.HookAsync("prompt", input);

            Assert.Equal((0, ""), (first.ExitCode, first.Stderr));
            Assert.Equal($"{placeholder} -> DM-1", AdditionalContext(first.Stdout, "UserPromptSubmit"));
            Assert.Equal((0, "", ""), second);
        }
    }

    public sealed partial class Budget
    {
        [Fact]
        [SupportedOSPlatform("windows")]
        public async Task HubHangs_HookGivesUpAtItsDeadline()
        {
            var ct = TestContext.Current.CancellationToken;
            var pipeName = $"agents-hub-test-{Guid.NewGuid():N}";
            var local = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(local);
            try
            {
                // accepts and never answers; owned as the hub owns its pipe, or the client refuses it as an impostor
                await using var server = NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0,
                    new WindowsTransportSecurity().CreatePipeSecurity());
                var accepted = server.WaitForConnectionAsync(ct);
                // the budget counts from process start, so on a loaded machine a run may spend it before the connect: such a run must
                // be as clean and as bounded, and another is made; the pending accept serves the next run
                for (var attempt = 1; ; attempt++)
                {
                    var info = AghubRunner.Info(pipeName, local);
                    info.Arguments = "hook session-start";
                    info.Environment.Remove("CLAUDE_CODE_SESSION_ID");

                    var clock = Stopwatch.StartNew();
                    var run = await AghubRunner.RunAsync(info, StartInput("hung-session", local));
                    clock.Stop();

                    Assert.Equal((0, "", ""), run);
                    Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2),
                        $"the hook ran {clock.ElapsedMilliseconds} ms");
                    // the hook has exited: a connect it made still holds the pipe's one instance (its accept may trail on a
                    // pool thread), so a probe finds the pipe busy; a free instance means the run never reached it
                    if (!InstanceFree(pipeName))
                    {
                        await accepted;
                        return;
                    }

                    Assert.True(attempt < 5, "no hook run reached the pipe");
                    await accepted; // the probe's connect: undone, so the next run finds the instance free
                    server.Disconnect();
                    accepted = server.WaitForConnectionAsync(ct);
                }
            }
            finally
            {
                Directory.Delete(local, true);
            }
        }

        /// <summary>False when the pipe's one instance is taken; a successful probe's connect stays with the server.</summary>
        private static bool InstanceFree(string pipeName)
        {
            using var probe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
            try
            {
                probe.Connect(0);
                return true;
            }
            catch (TimeoutException)
            {
                return false;
            }
        }
    }

    public sealed partial class Budget
    {
        [Fact(Explicit = true)]
        public async Task SessionStart_AckRefused_CapsuleStaysOnStdout_OneStderrLine_Exit0()
        {
            var (run, _) = await RunWithAckAsync(_ =>
                throw new RpcException(new Status(StatusCode.FailedPrecondition, "ack refused")));

            Assert.Equal(0, run.Exit);
            Assert.Equal(AckFaultHub.Text, AdditionalContext(run.Out, "SessionStart"));
            Assert.Contains("ack refused", Assert.Single(run.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        }
    }

    public sealed partial class Budget
    {
        [Fact]
        public async Task SessionStart_AckHangs_CapsuleStaysOnStdout_HookGivesUpAtItsDeadline()
        {
            var (run, elapsed) = await RunWithAckAsync(call => Task.Delay(Timeout.Infinite, call.CancellationToken));

            Assert.Equal((0, ""), (run.Exit, run.Error));
            Assert.Equal(AckFaultHub.Text, AdditionalContext(run.Out, "SessionStart"));
            Assert.True(elapsed < TimeSpan.FromSeconds(2), $"the hook ran {elapsed.TotalMilliseconds:0} ms");
        }
    }

    /// <summary><c>AckCapsule</c> does what the test gave it.</summary>
    private sealed class AckFaultHub(Func<ServerCallContext, Task> ack) : Hub.HubBase
    {
        public const string Text = "capsule:\n  project: DM\n";
        private int _ackCalls;

        public int AckCalls => Volatile.Read(ref _ackCalls);

        public override Task<CapsuleReply> SessionStart(SessionStartRequest request, ServerCallContext context)
        {
            return Task.FromResult(new CapsuleReply { Text = Text, ProjectKey = "DM", LastSeq = 7 });
        }

        public override async Task<AckCapsuleReply> AckCapsule(AckCapsuleRequest request, ServerCallContext context)
        {
            Interlocked.Increment(ref _ackCalls);
            await ack(context);
            return new AckCapsuleReply();
        }
    }
}
