using System.Globalization;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Upgrade;

/// <summary>The service steps of the swap orders, every wait on the machine's clock.</summary>
public sealed class HubService(InstallMachine machine)
{
    public const string Name = RegisteredService.Name;

    public static readonly TimeSpan StopWait = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan StopPoll = TimeSpan.FromMilliseconds(200);

    public static readonly TimeSpan RestoreWait = TimeSpan.FromSeconds(120);

    public static readonly TimeSpan RestorePoll = TimeSpan.FromMilliseconds(250);

    public static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(60);

    public static readonly TimeSpan PipeConnect = TimeSpan.FromSeconds(2);

    /// <summary><c>absent</c> without a service, <c>unknown</c> when it cannot be read.</summary>
    public string State()
    {
        try
        {
            return machine.Services.Query(Name)?.State.ToString() ?? "absent";
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            return "unknown";
        }
    }

    public static bool Is(string state, ServiceState expected)
    {
        return string.Equals(state, expected.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Null when none runs.</summary>
    public ProcessFacts? Process()
    {
        return machine.Services.Query(Name)?.ProcessId is { } id ? machine.Processes.Find(id) : null;
    }

    /// <summary>A stopped service is left alone.</summary>
    public async Task StopAsync(CancellationToken ct)
    {
        if (Is(State(), ServiceState.Stopped))
            return;
        machine.Services.Stop(Name);
        if (!Is(await WaitStateAsync([ServiceState.Stopped], StopWait, StopPoll, ct).ConfigureAwait(false), ServiceState.Stopped))
            throw new TimeoutException($"not within {StopWait.TotalSeconds:0} s: service {Name} stopped");
    }

    public void Start()
    {
        machine.Services.Start(Name);
    }

    /// <summary>Waits on the handle of the process read before the stop; throws when it still runs after <see cref="ExitWait" />.</summary>
    public async Task<string> WaitExitAsync(ProcessFacts process, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(process);
        var start = machine.Time.GetUtcNow();
        if (!await machine.Processes.WaitForExitAsync(process.Id, process.StartedUtc, ExitWait, ct).ConfigureAwait(false))
            throw new TimeoutException(string.Create(CultureInfo.InvariantCulture,
                $"process {process.Id} still runs {ExitWait.TotalSeconds:0} s after the stop"));
        var ms = (machine.Time.GetUtcNow() - start).TotalMilliseconds;
        return string.Create(CultureInfo.InvariantCulture, $"process {process.Id} exited {ms:0} ms after the stop");
    }

    /// <summary>Returns the last state read.</summary>
    public async Task<string> WaitStateAsync(IReadOnlyList<ServiceState> states, TimeSpan timeout, TimeSpan poll, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(states);
        var deadline = machine.Time.GetUtcNow() + timeout;
        while (true)
        {
            var now = State();
            if (states.Any(s => Is(now, s)) || machine.Time.GetUtcNow() >= deadline)
                return now;
            await Task.Delay(poll, machine.Time, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Fails at once when the service stops instead.</summary>
    public async Task WaitPipeAsync(string pipe, CancellationToken ct)
    {
        var deadline = machine.Time.GetUtcNow() + StopWait;
        while (true)
        {
            if (Is(State(), ServiceState.Stopped))
                throw new InvalidOperationException(
                    $"service {Name} stopped after its start: see the Application event log, source {RegisteredService.EventSource}");
            if (machine.Pipes.Exists(pipe))
                return;
            if (machine.Time.GetUtcNow() > deadline)
                throw new TimeoutException($"not within {StopWait.TotalSeconds:0} s: pipe {pipe} served");
            await Task.Delay(StopPoll, machine.Time, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Throws unless the pipe's owner is <paramref name="accountSid" />.</summary>
    public async Task<PipeServerFacts> AssertOwnerAsync(string pipe, string accountSid, CancellationToken ct)
    {
        var server = await machine.Pipes.ProbeAsync(pipe, PipeConnect, ct).ConfigureAwait(false) ??
                     throw new TimeoutException($"pipe {pipe} accepted no connection within {PipeConnect.TotalSeconds:0} s");
        if (!string.Equals(server.OwnerSid, accountSid, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"pipe {pipe} is owned by {server.OwnerSid}, not by the account {accountSid}");
        return server;
    }

    /// <summary>The published registration runs: its pipe is served and owned by the account.</summary>
    public async Task ServesAsync(string pipe, string accountSid, CancellationToken ct)
    {
        await WaitPipeAsync(pipe, ct).ConfigureAwait(false);
        await AssertOwnerAsync(pipe, accountSid, ct).ConfigureAwait(false);
    }
}
