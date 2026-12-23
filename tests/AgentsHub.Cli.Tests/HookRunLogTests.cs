using System.Text;
using AgentsHub.TestSupport;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.Cli.Tests;

public sealed class HookRunLogTests : IDisposable
{
    private static readonly DateTime Started = new(2100, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-runlog-").FullName;

    private string JournalDir => Path.Combine(_root, "AgentsHub", "hook-journal");
    private string JournalPath => Path.Combine(JournalDir, "hook-runs-2100-01.jsonl");
    private string FlagPath => Path.Combine(_root, "power-mode.json");

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private static MemoryStream Input(string json)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(json));
    }

    private static MemoryStream BashInput()
    {
        return Input("""{"session_id":"s-run","cwd":"C:\\work\\sandbox","tool_name":"Bash","tool_input":{"command":"ls"}}""");
    }

    private (HookHost Host, FakeHub Hub, StringWriter Error) Host(FakeTimeProvider clock,
        Func<string, byte[], CancellationToken, Task>? append = null)
    {
        var hub = new FakeHub { Time = clock };
        hub.Env["LOCALAPPDATA"] = _root;
        hub.Env[HookPowerState.FlagVariable] = FlagPath;
        var error = new StringWriter { NewLine = "\n" };
        var host = new HookHost(new StringWriter(), error, name => hub.Env.GetValueOrDefault(name), () => hub)
        {
            Clock = clock,
            Meter = new FixedMeter(new HookRunSample(Started.AddMilliseconds(-40), 12, 37.5)),
            AppendRun = append ?? HookRunLog.AppendAsync
        };
        return (host, hub, error);
    }

    [Fact]
    public async Task RunAsync_PostToolInBudget_AppendsOneRowWithTheMetersFiguresAndThePowerState()
    {
        await File.WriteAllTextAsync(FlagPath, """{"mode":"eco","battery":{"mains":false}}""",
            TestContext.Current.CancellationToken);
        var clock = new FakeTimeProvider(new DateTimeOffset(Started).AddMilliseconds(60));
        var (host, hub, error) = Host(clock);
        using var input = BashInput();

        await JournalledHook.RunAsync(["post-tool"], input, host, startedUtc: Started)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        var line = Assert.Single(await File.ReadAllLinesAsync(JournalPath, TestContext.Current.CancellationToken));
        Assert.Equal(
            """{"at":"2100-01-01T12:00:00.0600000Z","verb":"post-tool","ms":100,"runMs":60,"cpuMs":12,"load":37.5,"power":"eco","cut":false}""",
            line);
        Assert.Equal("", error.ToString());
        Assert.DoesNotContain(hub.Calls, c => c.Rpc.Contains("Journal", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_PreToolCut_WritesTheCutLogLineAndACutRow()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(Started).AddHours(1));
        var (host, hub, error) = Host(clock);
        hub.Stalls.Add("Push");
        using var input = BashInput();

        await JournalledHook.RunAsync(["pre-tool"], input, host, startedUtc: Started)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal("""{"at":"2100-01-01T13:00:00.0000000Z","verb":"pre-tool","ms":3600000}""",
            Assert.Single(await File.ReadAllLinesAsync(Path.Combine(_root, "AgentsHub", HookCommand.CutLogFile),
                TestContext.Current.CancellationToken)));
        var row = HookRunJournal.Parse(Assert.Single(
            await File.ReadAllLinesAsync(JournalPath, TestContext.Current.CancellationToken)));
        Assert.Equal(("pre-tool", true, "mains"), (row?.Verb, row?.Cut, row?.Power));
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public async Task RunAsync_EndsOneMsBeforeTheDeadline_WriteStalls_ReturnsAfterOneCap_99MsPastTheBudget()
    {
        var deadline = new DateTimeOffset(Started) + HookCommand.Budget;
        var clock = new FakeTimeProvider(deadline.AddMilliseconds(-1));
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (host, _, error) = Host(clock, (_, _, _) =>
        {
            reached.TrySetResult();
            return Task.Delay(Timeout.Infinite, CancellationToken.None);
        });
        var run = JournalledHook.RunAsync(["post-tool"], Stream.Null, host, startedUtc: Started);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        clock.Advance(TimeSpan.FromMilliseconds(99));
        Assert.False(run.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        await run.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.StartsWith("aghub hook post-tool: run journal not written: ", error.ToString(),
            StringComparison.Ordinal);
        Assert.Single(error.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task RunAsync_EndsOneMsBeforeTheDeadline_WriteTakes50Ms_RowWritten()
    {
        var writeTime = TimeSpan.FromMilliseconds(50);
        var clock = new FakeTimeProvider(new DateTimeOffset(Started) + HookCommand.Budget - TimeSpan.FromMilliseconds(1));
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (host, _, error) = Host(clock, async (path, line, ct) =>
        {
            var slow = Task.Delay(writeTime, clock, ct);
            reached.TrySetResult();
            await slow;
            await HookRunLog.AppendAsync(path, line, ct);
        });
        var run = JournalledHook.RunAsync(["post-tool"], Stream.Null, host, startedUtc: Started);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        clock.Advance(TimeSpan.FromMilliseconds(50));
        await run.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal("", error.ToString());
        Assert.Single(await File.ReadAllLinesAsync(JournalPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RunAsync_CutRun_CutLineWritten_RowStalls_ReturnsAfterOneCap()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(Started).AddHours(1));
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (host, _, error) = Host(clock, (_, _, _) =>
        {
            reached.TrySetResult();
            return Task.Delay(Timeout.Infinite, CancellationToken.None);
        });
        // the clock is an hour past the start: the budget has cut the run before it began
        var run = JournalledHook.RunAsync(["pre-tool"], Stream.Null, host, startedUtc: Started);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        clock.Advance(TimeSpan.FromMilliseconds(99));
        Assert.False(run.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        await run.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Single(await File.ReadAllLinesAsync(Path.Combine(_root, "AgentsHub", HookCommand.CutLogFile),
            TestContext.Current.CancellationToken));
        Assert.StartsWith("aghub hook pre-tool: run journal not written: ", error.ToString(), StringComparison.Ordinal);
        Assert.Single(error.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary><see cref="HookRunLog.CutLogged" /> duplicates the private <c>HookCommand.LogsCuts</c>: the two must agree for every verb.</summary>
    [Theory]
    [InlineData("session-start")]
    [InlineData("prompt")]
    [InlineData("pre-tool")]
    [InlineData("post-tool")]
    [InlineData("subagent-start")]
    [InlineData("end")]
    public async Task CutLogged_MatchesHookCommand(string verb)
    {
        var cutLog = Path.Combine(_root, "AgentsHub", HookCommand.CutLogFile);
        var (plain, _, _) = Host(new FakeTimeProvider(new DateTimeOffset(Started).AddHours(1)));
        await HookCommand.RunAsync([verb], Stream.Null, plain, startedUtc: Started)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        var byCommand = File.Exists(cutLog);
        if (byCommand)
            File.Delete(cutLog);
        var (journalled, _, _) = Host(new FakeTimeProvider(new DateTimeOffset(Started).AddHours(1)));

        await JournalledHook.RunAsync([verb], Stream.Null, journalled, startedUtc: Started)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal((byCommand, byCommand), (File.Exists(cutLog), HookRunLog.CutLogged.Contains(verb)));
    }

    [Fact]
    public async Task RunAsync_FirstWriteOfAMonth_DeletesMonthFilesOverThreeMonthsOld()
    {
        Directory.CreateDirectory(JournalDir);
        string[] old = ["hook-runs-2099-09.jsonl", "hook-runs-2098-12.jsonl"];
        string[] kept = ["hook-runs-2099-10.jsonl", "hook-runs-2099-12.jsonl", "hook-runs.jsonl", "notes.txt"];
        foreach (var name in old.Concat(kept))
            await File.WriteAllTextAsync(Path.Combine(JournalDir, name), "{}\n", TestContext.Current.CancellationToken);
        var (host, _, error) = Host(new FakeTimeProvider(new DateTimeOffset(Started)));

        await JournalledHook.RunAsync(["post-tool"], Stream.Null, host, startedUtc: Started)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal("", error.ToString());
        Assert.Single(await File.ReadAllLinesAsync(JournalPath, TestContext.Current.CancellationToken));
        string[] left = [.. kept.Append("hook-runs-2100-01.jsonl").Order(StringComparer.Ordinal)];
        Assert.Equal(left, Directory.EnumerateFiles(JournalDir).Select(Path.GetFileName).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task RunAsync_LaterWriteOfTheMonth_DeletesNothing()
    {
        Directory.CreateDirectory(JournalDir);
        var old = Path.Combine(JournalDir, "hook-runs-2099-09.jsonl");
        await File.WriteAllTextAsync(old, "{}\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(JournalPath, "", TestContext.Current.CancellationToken);
        var (host, _, _) = Host(new FakeTimeProvider(new DateTimeOffset(Started)));

        await JournalledHook.RunAsync(["post-tool"], Stream.Null, host, startedUtc: Started)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.True(File.Exists(old));
        Assert.Single(await File.ReadAllLinesAsync(JournalPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RunAsync_OldMonthFileCannotBeDeleted_Ignored_RowWritten()
    {
        Directory.CreateDirectory(JournalDir);
        var old = Path.Combine(JournalDir, "hook-runs-2099-09.jsonl");
        await File.WriteAllTextAsync(old, "{}\n", TestContext.Current.CancellationToken);
        var (host, _, error) = Host(new FakeTimeProvider(new DateTimeOffset(Started)));

        await using (new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.Read))
            await JournalledHook.RunAsync(["post-tool"], Stream.Null, host, startedUtc: Started)
                .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal("", error.ToString());
        Assert.True(File.Exists(old));
        Assert.Single(await File.ReadAllLinesAsync(JournalPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RunAsync_JournalWriteFails_OneStderrLine_NoThrow()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(Started));
        var (host, _, error) = Host(clock, (_, _, _) => throw new IOException("disk gone"));
        using var input = BashInput();

        await JournalledHook.RunAsync(["post-tool"], input, host, startedUtc: Started)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal("aghub hook post-tool: run journal not written: disk gone\n", error.ToString());
    }

    [Fact]
    public async Task RunAsync_JournalDirectoryCannotBeMade_OneStderrLine_NoThrow()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(Started));
        var (host, _, error) = Host(clock);
        Directory.CreateDirectory(Path.Combine(_root, "AgentsHub"));
        await File.WriteAllTextAsync(Path.Combine(_root, "AgentsHub", "hook-journal"), "a file, not a directory",
            TestContext.Current.CancellationToken);
        using var input = BashInput();

        await JournalledHook.RunAsync(["post-tool"], input, host, startedUtc: Started)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.StartsWith("aghub hook post-tool: run journal not written: ", error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(JournalPath));
    }
    [Fact]
    public async Task RunAsync_NoLocalAppData_WritesNoRow()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(Started));
        var called = false;
        var (host, hub, error) = Host(clock, (_, _, _) =>
        {
            called = true;
            return Task.CompletedTask;
        });
        hub.Env["LOCALAPPDATA"] = null;
        using var input = BashInput();

        await JournalledHook.RunAsync(["post-tool"], input, host, startedUtc: Started)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal((false, ""), (called, error.ToString()));
    }

    [Fact]
    public async Task RunAsync_ContractVerb_WritesNoRow()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(Started));
        var (host, _, _) = Host(clock);
        using var input = Input("");

        await JournalledHook.RunAsync([HookContract.Verb], input, host, startedUtc: Started)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.False(File.Exists(JournalPath));
    }

    private sealed class FixedMeter(HookRunSample sample) : IHookRunMeter
    {
        public MachineTimes Begin()
        {
            return new MachineTimes(1, 2);
        }

        public HookRunSample End(MachineTimes begin)
        {
            Assert.Equal(new MachineTimes(1, 2), begin);
            return sample;
        }
    }
}
