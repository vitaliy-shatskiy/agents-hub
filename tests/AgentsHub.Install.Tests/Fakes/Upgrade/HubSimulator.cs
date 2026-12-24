using AgentsHub.Contracts.Security;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Settings;
using AgentsHub.TestSupport;

namespace AgentsHub.Install.Tests.Fakes.Upgrade;

/// <summary>
///     The hub process the fake service manager starts, played between ticks of the fake clock: a running service serves
///     the swap pipe when its Environment holds <c>Hub__Swap</c>, else the agents' pipe.
/// </summary>
internal sealed class HubSimulator(FakeMachine fake, string accountSid)
{
    /// <summary>The shortest poll of the upgrade's waits.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(200);

    /// <summary>Well past every wait of the upgrade: beyond it the run is hung.</summary>
    public const int MaxTicks = 5000;

    private readonly HashSet<int> _started = [];
    private (string Pipe, int Pid)? _served;

    /// <summary>Arranges the hub running now.</summary>
    public void Running(int pid, string pipe)
    {
        _started.Add(pid);
        _served = (pipe, pid);
        fake.Pipes.Serve(pipe, new PipeServerFacts(accountSid, pid));
    }

    /// <summary>Lets the hub catch up and the clock move whenever <paramref name="run" /> waits.</summary>
    public Task<T> DriveAsync<T>(Func<Task<T>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return FakeClockDrive.DriveAsync(run, fake.Time, Tick, MaxTicks, Catch);
    }

    private void Catch()
    {
        var facts = fake.Services.Query(RegisteredService.Name);
        (string Pipe, int Pid)? serve = null;
        if (facts is { State: ServiceState.Running, ProcessId: { } pid })
        {
            var environment = fake.Registry.ReadMultiString(RegisteredService.Key, "Environment") ?? [];
            var pipe = SettingLines.ValueOf(environment, "Hub__PipeName") ?? HubLines.PipeName;
            var swap = SettingLines.ValueOf(environment, SwapPipe.Setting.TrimEnd('='));
            serve = (swap is null ? pipe : SwapPipe.Name(pipe, swap), pid);
            if (_started.Add(pid))
                fake.Processes.Add(new ProcessFacts(pid, fake.Time.GetUtcNow(), facts.ImagePath));
        }

        if (serve == _served)
            return;
        if (_served is { } old)
            fake.Pipes.Close(old.Pipe);
        if (serve is { } now)
            fake.Pipes.Serve(now.Pipe, new PipeServerFacts(accountSid, now.Pid));
        _served = serve;
    }
}
