using System.Diagnostics;
using System.Runtime.Versioning;
using AgentsHub.Cli.Machine;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>The probe's <c>sc.exe</c> queries on this machine (read-only, at most 3 s each): a spawned exe, so integration.</summary>
[Trait("Category", "Integration")]
public sealed class WindowsDeployMachineScTests
{
    private const string NoSuchService = "AgentsHubNoSuchService9b";

    [Fact]
    public async Task FailureAsync_UnknownService_IsNotRead()
    {
        if (!OperatingSystem.IsWindows())
            return;
        // sc.exe answers a service that does not exist with a non-zero exit: its text is never taken
        Assert.Null(await new WindowsDeployMachine().FailureAsync(NoSuchService, TestContext.Current.CancellationToken));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task FailureAsync_CallerCancelsWhileTheQueryHangs_TheProcessIsKilledAndTheCancelThrown()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Process? hung = null;
        // a query that does not answer while the caller waits: ping for a minute instead of sc.exe
        var machine = new WindowsDeployMachine(startSc: psi =>
        {
            var hang = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"))
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "-n", "60", "127.0.0.1" })
                hang.ArgumentList.Add(arg);
            var p = Process.Start(hang);
            hung = p is null ? null : Process.GetProcessById(p.Id);
            return p;
        });
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        try
        {
            var query = Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                machine.FailureAsync(NoSuchService, cancel.Token));
            Assert.NotNull(hung);
            await cancel.CancelAsync();

            await query;
            // bounded: a query left running (not killed) outlives this wait and fails the test
            using var exited = new CancellationTokenSource(TestTimeouts.Hang);
            await hung.WaitForExitAsync(exited.Token);
        }
        finally
        {
            if (hung is { HasExited: false })
                hung.Kill();
            hung?.Dispose();
        }
    }

    [Fact]
    public async Task ServiceAndFailureAsync_InstalledService_ReadStateAndRecoveryFromScExe()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var machine = new WindowsDeployMachine(scLimit: TestTimeouts.Hang);
        var service = await machine.ServiceAsync("EventLog", TestContext.Current.CancellationToken);
        Assert.Equal("RUNNING", service?.State);
        Assert.Contains("SERVICE_NAME: EventLog",
            await machine.FailureAsync("EventLog", TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }
}
