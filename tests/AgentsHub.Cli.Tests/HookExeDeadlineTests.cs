using System.Globalization;
using System.Runtime.Versioning;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>Each hook verb of the published aghub-hook.exe ends by its own budget when the hub takes every call and never answers. How fast it ends is measured in the explicit runs (HookTests.Latency).</summary>
[SupportedOSPlatform("windows")]
[Collection(HookExeRunsAlone.Name)]
[Trait("Category", "Integration")]
public sealed class HookExeDeadlineTests : IDisposable
{
    /// <summary>The rpcs a hook verb may call: all of them stall, but the prompt's Heartbeat (it answers, its Push stalls).</summary>
    private static readonly string[] Rpcs =
        ["SessionStart", "AckCapsule", "Heartbeat", "SessionEnd", "FileChanged", "Push", "PushAck", "Pack"];

    /// <summary>A run that ended by its budget ends far inside this on any load; one that waits for the hub is killed at <see cref="HookExeProcess.Cap" />.</summary>
    private static readonly TimeSpan GaveUp = HookExeProcess.Cap / 2;

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-hookexe-").FullName;

    public static TheoryData<string, string> Verbs => new()
    {
        { "pre-tool", "pre-tool-push" },
        { "post-tool", "post-tool-memory-write" },
        { "session-start", "session-start-up" },
        { "subagent-start", "subagent-start" },
        { "prompt", "prompt-push" },
        { "end", "end" }
    };

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Theory]
    [MemberData(nameof(Verbs))]
    public Task Verb_StalledHub_GivesUpByItsBudget(string verb, string parityCase)
    {
        return AssertStalledRunAsync(verb, parityCase, 0);
    }

    /// <summary>A stall between the budget's start and main takes nothing from the run's budget after main.</summary>
    [Fact]
    public Task SubagentStart_StallBeforeMain_RunsItsWholeBudgetAfterMain()
    {
        return AssertStalledRunAsync("subagent-start", "subagent-start", 60);
    }

    private async Task AssertStalledRunAsync(string verb, string parityCase, int lateMainMs)
    {
        var ct = TestContext.Current.CancellationToken;
        var hub = new FakeHub();
        var (arranged, stdin) = await HookParityCases.ArrangeAsync(parityCase, hub, _root, ct);
        Assert.Equal(verb, arranged);
        await using var pipe = await PipeHub.StartAsync(hub, ct);
        await HookExeParityTests.WarmAsync(pipe, hub);
        // the prompt's heartbeat has a cap of its own: it answers here, so the push runs the whole budget
        foreach (var rpc in Rpcs.Where(rpc => !string.Equals(verb, "prompt", StringComparison.Ordinal) ||
                                           !string.Equals(rpc, "Heartbeat", StringComparison.Ordinal)))
            hub.Stalls.Add(rpc);
        var env = HookExeProcess.Env(hub, pipe.PipeName);
        env[HookTrace.Variable] = "1";
        if (lateMainMs > 0)
            env["AGHUB_HOOK_TEST_LATE_MAIN_MS"] = lateMainMs.ToString(CultureInfo.InvariantCulture);

        var r = await HookExeProcess.RunAsync([verb], stdin, env, _root);

        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{verb}: lived {r.Lived.TotalMilliseconds:0} ms, budget {HookCommand.BudgetFor([verb]).TotalMilliseconds:0} ms; {r.Stderr.Trim()}"));
        Assert.Equal((0, "", false), (r.ExitCode, r.Stdout, r.Killed));
        Assert.True(r.Lived < GaveUp, $"{verb} lived {r.Lived.TotalMilliseconds:0} ms: it waited for the hub");
        // the budget counts from the event reaching the code (the trace's main point), never from process start; 10 ms slack because main is marked just after the budget starts
        var ran = Mark(r.Stderr, "end") - Mark(r.Stderr, "main");
        Assert.True(ran >= HookCommand.BudgetFor([verb]).TotalMilliseconds - 10,
            $"{verb} was cut {ran} ms after main, under its budget");
    }

    private static int Mark(string stderr, string name)
    {
        var at = stderr.IndexOf($" {name}=", StringComparison.Ordinal);
        Assert.True(at >= 0, $"no {name} point in the trace: {stderr}");
        var digits = stderr[(at + name.Length + 2)..].TakeWhile(char.IsAsciiDigit).ToArray();
        return int.Parse(digits, CultureInfo.InvariantCulture);
    }
}