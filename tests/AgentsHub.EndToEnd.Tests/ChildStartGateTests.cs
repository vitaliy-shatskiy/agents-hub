using System.Diagnostics;
using AgentsHub.Core.Embedding;
using AgentsHub.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The worker's child inherits handles, so it starts under <see cref="ChildStarts.Gate" />: while git's pipe ends are
///     inheritable no worker is born.
/// </summary>
public sealed class ChildStartGateTests
{
    [Fact]
    public async Task WorkerStart_WaitsForTheGate()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the stand-in worker is cmd.exe");
        var none = CancellationToken.None;
        // a stand-in worker: it stays until its standard input ends, as the worker does
        var config = EmbeddingConfig.None with { WorkerPath = Path.Combine(Environment.SystemDirectory, "cmd.exe") };
        var launcher = new ProcessWorkerLauncher(config, NullLogger<ProcessWorkerLauncher>.Instance);
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var other = new Thread(() =>
        {
            lock (ChildStarts.Gate)
            {
                held.Set();
                release.Wait(TimeSpan.FromSeconds(30));
            }
        });
        other.Start();
        Task<IWorkerProcess> start;
        var thread = 0;
        try
        {
            Assert.True(held.Wait(TimeSpan.FromSeconds(10), none));
            start = Task.Run(() =>
            {
                Volatile.Write(ref thread, Environment.CurrentManagedThreadId);
                return launcher.Start("agents-hub.gate-test-" + Guid.NewGuid().ToString("N"));
            }, none);
            await Poll.UntilAsync(() => Volatile.Read(ref thread) is > 0 and var t && ChildStarts.IsWaiting(t),
                "the worker's start to wait at the gate", TestTimeouts.Hang, none);
            Assert.False(start.IsCompleted, "the worker started while another start held the gate");
        }
        finally
        {
            release.Set();
            other.Join();
        }

        using var worker = await start.WaitAsync(TestTimeouts.Hang, none);
        // the launcher runs it below normal priority and a busy machine may not schedule it for seconds: back to normal before
        // its stop by input
        using (var stand = Process.GetProcessById(worker.Id))
        {
            stand.PriorityClass = ProcessPriorityClass.Normal;
        }

        worker.RequestStop();
        Assert.True(await worker.WaitForExitAsync(TimeSpan.FromSeconds(20)));
    }
}
