using System.Runtime.Versioning;
using AgentsHub.Contracts.Security;
using AgentsHub.TestSupport;
using Google.Protobuf;

namespace AgentsHub.Cli.Tests;

/// <summary>The published NativeAOT aghub-hook.exe gives the bytes of every <see cref="HookParityCases" /> golden as a process on a pipe hub, so trimming, source-generated JSON and the pipe client run as they do live.</summary>
[SupportedOSPlatform("windows")]
[Collection(HookExeRunsAlone.Name)]
[Trait("Category", "Integration")]
public sealed class HookExeParityTests : IDisposable
{
    /// <summary>
    ///     Cases whose verb has two rpcs in flight at once (post-tool starts the FileChanged ping, then the push): the golden
    ///     holds
    ///     the order the calls started in, a hub on a pipe sees the order they arrive in, which HTTP/2 does not fix.
    /// </summary>
    private static readonly HashSet<string> ConcurrentCalls = ["post-tool-memory-write"];

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-hookexe-").FullName;

    public static TheoryData<string> Cases => [.. HookParityCases.Names];

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HookExe_SameBytesAsTheGolden(string name)
    {
        var golden = await HookParityCases.GoldenAsync(name, TestContext.Current.CancellationToken);
        var transcript = await RunCaseAsync(name, _root);
        if (ConcurrentCalls.Contains(name))
            (golden, transcript) = (CallsInAnyOrder(golden), CallsInAnyOrder(transcript));
        Assert.Equal(golden, transcript);
    }

    /// <summary>The budget is switched off (AGHUB_HOOK_TEST_NO_BUDGET): it is wall-clock, so a loaded machine would cut the output. The cut is tested by HookExeDeadlineTests.</summary>
    private static async Task<string> RunCaseAsync(string name, string root)
    {
        var ct = TestContext.Current.CancellationToken;
        var hub = new FakeHub();
        var (verb, stdin) = await HookParityCases.ArrangeAsync(name, hub, root, ct);
        await using var pipe = await PipeHub.StartAsync(hub, ct);
        await WarmAsync(pipe, hub);

        var env = HookExeProcess.Env(hub, pipe.PipeName);
        env["AGHUB_HOOK_TEST_NO_BUDGET"] = "1";
        var r = await HookExeProcess.RunAsync([verb], stdin, env, root);

        Assert.Equal((0, false), (r.ExitCode, r.Killed));
        return HookParityCases.Transcript(r.Stdout, r.Stderr, hub);
    }

    private static string CallsInAnyOrder(string transcript)
    {
        const string calls = "## calls\n";
        var at = transcript.IndexOf(calls, StringComparison.Ordinal) + calls.Length;
        var lines = transcript[at..].Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal);
        return transcript[..at] + string.Concat(lines.Select(l => l + "\n"));
    }

    /// <summary>One call from this process first, so the server's first-request start is not counted in the exe's budget.</summary>
    internal static async Task WarmAsync(PipeHub pipe, FakeHub hub)
    {
        using var client = new HubClient(pipe.PipeName, new WindowsTransportSecurity(pipeName: pipe.PipeName),
            TextWriter.Null);
        var replies = new Dictionary<string, Func<IMessage, IMessage>>(hub.Replies);
        hub.Replies["Heartbeat"] = _ => new HeartbeatReply();
        await new Hub.HubClient(client.Invoker()).HeartbeatAsync(new HeartbeatRequest(),
            cancellationToken: TestContext.Current.CancellationToken);
        hub.Replies.Clear();
        foreach (var (rpc, reply) in replies)
            hub.Replies[rpc] = reply;
        lock (hub.Calls)
        {
            hub.Calls.Clear();
        }
    }
}