using System.Diagnostics;
using System.Text;
using AgentsHub.TestSupport;
using Grpc.Core;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.Cli.Tests;

public sealed class HookHostTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-hookhost-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    /// <summary>A host built from another contract version must notice a change.</summary>
    [Fact]
    [Trait("Category", "Integration")]
    public async Task HookContract_BuiltAghub_PrintsVersionOne_Exit0()
    {
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "aghub.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in (string[])["hook", HookContract.Verb])
            info.ArgumentList.Add(a);
        // never the live hub: the verb connects to nothing, and a pipe nobody serves keeps it so if that ever changes
        info.Environment[HubClient.PipeVariable] = "aghub-test-none-" + Guid.NewGuid().ToString("N");
        info.Environment["LOCALAPPDATA"] = _root;
        using var aghub = Process.Start(info)!;
        aghub.StandardInput.Close();
        var stdout = aghub.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderr = aghub.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await aghub.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.Equal((0, "1\n", ""), (aghub.ExitCode, (await stdout).ReplaceLineEndings("\n"), await stderr));
        Assert.Equal(1, HookContract.Version);
    }

    /// <summary>The budget counts on <see cref="HookHost.Clock" />. The start lies in 2100: a budget read off the system clock would be decades long.</summary>
    [Fact]
    public async Task RunAsync_ClockPastTheBudget_CutsAtOnce_CutLogReadsTheClock()
    {
        var started = new DateTime(2100, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var clock = new FakeTimeProvider(new DateTimeOffset(started).AddHours(1));
        var hub = new FakeHub();
        hub.Env["LOCALAPPDATA"] = _root;
        hub.Stalls.Add("Push");
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new HookHost(output, error, name => hub.Env.GetValueOrDefault(name), () => hub) { Clock = clock };
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(
            """{"session_id":"s-clock","cwd":"C:\\work\\sandbox","tool_name":"Bash","tool_input":{"command":"ls"}}"""));

        await HookCommand.RunAsync(["pre-tool"], input, host, startedUtc: started)
            .WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);

        Assert.Equal(("", ""), (output.ToString(), error.ToString()));
        var line = Assert.Single(await File.ReadAllLinesAsync(Path.Combine(_root, "AgentsHub", HookCommand.CutLogFile),
            TestContext.Current.CancellationToken));
        Assert.Equal("""{"at":"2100-01-01T13:00:00.0000000Z","verb":"pre-tool","ms":3600000}""", line);
    }

    /// <summary>A call that ends with DeadlineExceeded at the budget's end, before the budget's timer fires, is still a cut and is logged.</summary>
    [Fact]
    public async Task RunAsync_CallEndsDeadlineExceededAtTheBudgetsEnd_TimerNotFired_StillLogsTheCut()
    {
        var started = new DateTime(2100, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var clock = new TimersNeverFire(started);
        var hub = new FakeHub();
        hub.Env["LOCALAPPDATA"] = _root;
        hub.Replies["Push"] = _ =>
        {
            clock.Now = started + HookCommand.PreToolBudget;
            throw new RpcException(new Status(StatusCode.DeadlineExceeded, "deadline exceeded"));
        };
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new HookHost(output, error, name => hub.Env.GetValueOrDefault(name), () => hub) { Clock = clock };
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(
            """{"session_id":"s-race","cwd":"C:\\work\\sandbox","tool_name":"Bash","tool_input":{"command":"ls"}}"""));

        await HookCommand.RunAsync(["pre-tool"], input, host, startedUtc: started)
            .WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);

        Assert.Equal(("", ""), (output.ToString(), error.ToString()));
        Assert.Contains(hub.Calls, c => string.Equals(c.Rpc, "Push", StringComparison.Ordinal));
        var line = Assert.Single(await File.ReadAllLinesAsync(Path.Combine(_root, "AgentsHub", HookCommand.CutLogFile),
            TestContext.Current.CancellationToken));
        Assert.Equal("""{"at":"2100-01-01T12:00:01.0000000Z","verb":"pre-tool","ms":1000}""", line);
    }

    private sealed class TimersNeverFire(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow()
        {
            return new DateTimeOffset(Now);
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            return new Never();
        }

        private sealed class Never : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                return true;
            }

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync()
            {
                return ValueTask.CompletedTask;
            }
        }
    }
}