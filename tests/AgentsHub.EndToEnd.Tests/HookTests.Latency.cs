using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The hooks on every tool call and prompt, timed from process start to drained output. The wall-clock budget needs a
///     quiet machine and is held by explicit tests (<c>--filter-class *HookTests* --explicit only</c>); regular runs hold
///     each hook to a ratio of a no-op run of the same verb timed beside it, which load slows alike.
/// </summary>
public partial class HookTests
{
    private const int LatencyRuns = 200;

    /// <summary>A hook that gave up by its budget ends far inside this on any load; one that waited for its call takes <see cref="TestTimeouts.Hang" />.</summary>
    private static readonly TimeSpan GaveUp = TestTimeouts.Hang / 2;

    /// <summary>The Windows power plan "Power saver": runs under it measure the plan, not the hook.</summary>
    private const string PowerSaverScheme = "a1841308-3541-4fab-bc81-f71556f20b4a";

    /// <summary>The most runs that may not reach the hub at all while <see cref="LatencyRuns" /> are timed.</summary>
    private const int MaxUnconnectedRuns = LatencyRuns / 4;

    /// <summary>
    ///     The most a hook run may take over a no-op run of the same verb (same process start, no call), as a median of pairs:
    ///     load slows both alike. Medians run near 2; 3.5 is about 60 to 90 ms more per run.
    /// </summary>
    private const double MaxRatio = 3.5;

    /// <summary>Enough that a burst of load on a few pairs does not move the median.</summary>
    private const int RatioPairs = 30;

    /// <summary>
    ///     The post-tool budget of <c>HookCommand.Budget</c> (the CLI assembly is not referenced here). The prompt test holds
    ///     a prompt run to the same target.
    /// </summary>
    private static readonly TimeSpan HookBudget = TimeSpan.FromMilliseconds(300);

    /// <summary>
    ///     A warm-up, then timed runs: p95 must stay under <see cref="HookBudget" />. A run the budget ended before the connect
    ///     timed only the process start and is replaced, at most <see cref="MaxUnconnectedRuns" /> of them.
    /// </summary>
    private static async Task P95UnderBudgetAsync(string verb, Func<string, string> input)
    {
        Assert.SkipWhen(OnPowerSaver(),
            "the active Windows power plan is Power saver: the timing would measure the plan, not the hook");
        await using var hub = await PushHub.StartAsync(new FakeMemory());
        var stdin = input(hub.Local);
        Assert.Equal(0, (await hub.HookAsync(verb, stdin)).Exit);

        var times = new double[LatencyRuns];
        int printed = 0, unconnected = 0;
        for (var i = 0; i < LatencyRuns;)
        {
            var clock = Stopwatch.StartNew();
            var run = await hub.HookAsync(verb, stdin, true);
            clock.Stop();
            Assert.Equal(0, run.Exit);
            if (PushHub.Connected(run))
            {
                printed += run.Out.Length > 0 ? 1 : 0;
                times[i++] = clock.Elapsed.TotalMilliseconds;
                continue;
            }

            Assert.Equal("", run.Out);
            Assert.True(++unconnected <= MaxUnconnectedRuns, $"hook {verb}: {unconnected} runs never reached the hub");
        }

        Array.Sort(times);
        var p95 = times[(int)Math.Ceiling(0.95 * LatencyRuns) - 1];
        TestContext.Current.TestOutputHelper!.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"hook {verb}: {LatencyRuns} runs, p50 {times[LatencyRuns / 2 - 1]:F0} ms, p95 {p95:F0} ms, max {times[^1]:F0} ms, printed {printed} of {LatencyRuns}, {unconnected} more never reached the hub"));
        Assert.True(p95 < HookBudget.TotalMilliseconds, $"hook {verb}: p95 {p95:F0} ms");
    }

    /// <summary>
    ///     The median ratio of hook runs to no-op runs, timed in pairs, must stay under <see cref="MaxRatio" />;
    ///     <paramref name="hook" /> gives null for a run to replace.
    /// </summary>
    private static async Task WithinRatioOfNoOpAsync(string verb, Func<Task<double>> noOp, Func<Task<double?>> hook)
    {
        await noOp();
        await hook();
        var (ratios, noOps, hooks) = (new List<double>(RatioPairs), new List<double>(RatioPairs),
            new List<double>(RatioPairs));
        var replaced = 0;
        while (ratios.Count < RatioPairs)
        {
            var b = await noOp();
            if (await hook() is not { } h)
            {
                Assert.True(++replaced <= RatioPairs / 4, $"hook {verb}: {replaced} runs never reached the hub");
                continue;
            }

            noOps.Add(b);
            hooks.Add(h);
            ratios.Add(h / b);
        }

        var median = Median(ratios);
        TestContext.Current.TestOutputHelper!.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"hook {verb}: {RatioPairs} pairs, median no-op {Median(noOps):F0} ms, median hook {Median(hooks):F0} ms, median ratio {median:F2} (max {MaxRatio:F1}), {replaced} replaced"));
        Assert.True(median < MaxRatio, $"hook {verb}: median ratio to a no-op run {median:F2}");
    }

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count % 2 == 1
            ? sorted[sorted.Count / 2]
            : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }

    private static async Task<double> TimedNoOpAsync(PushHub hub, string verb, string stdin)
    {
        var connections = hub.Connections;
        var clock = Stopwatch.StartNew();
        var run = await hub.HookAsync(verb, stdin);
        clock.Stop();
        Assert.Equal((0, "", ""), run);
        Assert.Equal(connections, hub.Connections);
        return clock.Elapsed.TotalMilliseconds;
    }

    /// <summary>Null for a run the budget ended before the connect.</summary>
    private static async Task<double?> TimedConnectedAsync(PushHub hub, string verb, string stdin)
    {
        var clock = Stopwatch.StartNew();
        var run = await hub.HookAsync(verb, stdin, true);
        clock.Stop();
        Assert.Equal(0, run.Exit);
        if (PushHub.Connected(run))
            return clock.Elapsed.TotalMilliseconds;
        Assert.Equal("", run.Out);
        return null;
    }

    private static string PromptAt(string session, string cwd, string prompt)
    {
        return JsonSerializer.Serialize(new
        {
            session_id = session, cwd, hook_event_name = "UserPromptSubmit", prompt
        });
    }

    /// <summary>False elsewhere, or when <c>powercfg</c> cannot tell.</summary>
    private static bool OnPowerSaver()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        var info = new ProcessStartInfo("powercfg", "/getactivescheme")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        using var p = Process.Start(info) ?? throw new InvalidOperationException("powercfg did not start");
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return output.Contains(PowerSaverScheme, StringComparison.OrdinalIgnoreCase);
    }

    public sealed partial class Budget
    {
        /// <summary>A wall-clock budget, run alone (explicit): other processes on the machine break a p95 the hook keeps.</summary>
        [Fact(Explicit = true)]
        public Task PostTool_p95_Under300ms()
        {
            return P95UnderBudgetAsync("post-tool",
                local => ToolInput("p95-session", local, "Read", Path.Combine(local, "repo", "src", "Pipe.cs")));
        }

        [Fact(Explicit = true)]
        public Task Prompt_p95_Under300ms()
        {
            return P95UnderBudgetAsync("prompt",
                local => PromptAt("p95-session", local, "Which pipe name does the hub serve?"));
        }

        /// <summary>PreToolUse runs before every matched tool call, so each such call pays this.</summary>
        [Fact(Explicit = true)]
        public Task PreTool_p95_Under300ms()
        {
            return P95UnderBudgetAsync("pre-tool",
                local => ToolInput("p95-session", local, "Read", Path.Combine(local, "repo", "src", "Pipe.cs")));
        }
    }

    public sealed partial class Budget
    {
        [Fact(Explicit = true)]
        public async Task PreTool_HubAnswers_WithinRatioOfANoOpRun()
        {
            await using var hub = await PushHub.StartAsync(new FakeMemory());
            var stdin = ToolInput("ratio-session", hub.Local, "Bash",
                Path.Combine(hub.Local, "repo", "src", "Pipe.cs"));
            var noOp = JsonSerializer.Serialize(new
            { session_id = "ratio-session", cwd = hub.Local, hook_event_name = "PreToolUse" }); // no tool: no call

            await WithinRatioOfNoOpAsync("pre-tool", () => TimedNoOpAsync(hub, "pre-tool", noOp),
                () => TimedConnectedAsync(hub, "pre-tool", stdin));
        }

        [Fact(Explicit = true)]
        public async Task PostTool_HubAnswers_WithinRatioOfANoOpRun()
        {
            await using var hub = await PushHub.StartAsync(new FakeMemory());
            var stdin = ToolInput("ratio-session", hub.Local, "Read",
                Path.Combine(hub.Local, "repo", "src", "Pipe.cs"));
            var noOp = ToolInput("ratio-session", hub.Local, "Bash",
                Path.Combine(hub.Local, "repo", "src", "Pipe.cs")); // no call: not a file tool

            await WithinRatioOfNoOpAsync("post-tool", () => TimedNoOpAsync(hub, "post-tool", noOp),
                () => TimedConnectedAsync(hub, "post-tool", stdin));
        }

        [Fact(Explicit = true)]
        public async Task Prompt_HubAnswers_WithinRatioOfANoOpRun()
        {
            await using var hub = await PushHub.StartAsync(new FakeMemory());
            var stdin = PromptAt("ratio-session", hub.Local, "Which pipe name does the hub serve?");
            // a prompt nobody typed still calls the hub, so the no-op is a post-tool run of a tool that is no file tool
            var noOp = ToolInput("ratio-session", hub.Local, "Bash", Path.Combine(hub.Local, "repo", "src", "Pipe.cs"));

            await WithinRatioOfNoOpAsync("prompt", () => TimedNoOpAsync(hub, "post-tool", noOp),
                () => TimedConnectedAsync(hub, "prompt", stdin));
        }
    }
}
