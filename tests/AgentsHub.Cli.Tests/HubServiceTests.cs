using AgentsHub.Install.Machine;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Upgrade;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>The service waits of a version swap on the fake clock: stop and pipe 30 s polled every 200 ms, pipe owner read with a 2 s connect, old process exit 60 s.</summary>
public sealed class HubServiceTests
{
    /// <summary>Ticks a wait may take before the drive calls it hung: 30 s are 150 polls, the rest is slack for a lagging continuation.</summary>
    private const int MaxTicks = 3000;

    private const string Pipe = "agents-hub";

    private readonly FakeMachine _fake = new();

    public HubServiceTests()
    {
        _fake.Services.Set(new ServiceFacts(HubService.Name, ServiceState.Running, ServiceStartMode.Automatic, true,
            @"C:\ProgramData\AgentsHub\bin\current\AgentsHub.Core.exe", @".\aghub", 4000));
    }

    [Fact]
    public async Task Stop_NeverSettles_FailsAfter30sOfPollsEvery200ms()
    {
        var services = new StuckStop(_fake.Services);
        var hub = new HubService(_fake.Machine with { Services = services });
        var start = _fake.Time.GetUtcNow();

        var failure = await Assert.ThrowsAsync<TimeoutException>(() => DriveAsync(() => hub.StopAsync(TestContext.Current.CancellationToken)));

        Assert.Equal("not within 30 s: service AgentsHub stopped", failure.Message);
        var elapsed = _fake.Time.GetUtcNow() - start;
        Assert.True(elapsed >= HubService.StopWait, $"gave up after {elapsed}");
        Assert.InRange(services.Queries, 3, (int)(HubService.StopWait / HubService.StopPoll) + 2);
    }

    [Fact]
    public async Task WaitPipe_NeverServed_FailsAfter30s()
    {
        var hub = new HubService(_fake.Machine);
        var start = _fake.Time.GetUtcNow();

        var failure = await Assert.ThrowsAsync<TimeoutException>(() => DriveAsync(() => hub.WaitPipeAsync(Pipe, TestContext.Current.CancellationToken)));

        Assert.Equal($"not within 30 s: pipe {Pipe} served", failure.Message);
        Assert.True(_fake.Time.GetUtcNow() - start >= HubService.StopWait, $"gave up after {_fake.Time.GetUtcNow() - start}");
    }

    [Fact]
    public async Task AssertOwner_ConnectsWithin2s_NoConnectionNamed()
    {
        var pipes = new TimedPipes(null);
        var hub = new HubService(_fake.Machine with { Pipes = pipes });

        var failure = await Assert.ThrowsAsync<TimeoutException>(() =>
            hub.AssertOwnerAsync(Pipe, "S-1-5-21-1-2-3-1002", TestContext.Current.CancellationToken));

        Assert.Equal(TimeSpan.FromSeconds(2), pipes.ConnectTimeout);
        Assert.Equal($"pipe {Pipe} accepted no connection within 2 s", failure.Message);
    }

    [Fact]
    public async Task WaitExit_StillRunning_WaitedOnItsHandleFor60s()
    {
        var process = new ProcessFacts(4000, _fake.Time.GetUtcNow(), @"C:\ProgramData\AgentsHub\bin\v1\AgentsHub.Core.exe");
        _fake.Processes.Add(process, staysAlive: true);
        var processes = new TimedExit(_fake.Processes);
        var hub = new HubService(_fake.Machine with { Processes = processes });

        var failure = await Assert.ThrowsAsync<TimeoutException>(() => hub.WaitExitAsync(process, TestContext.Current.CancellationToken));

        Assert.Equal(TimeSpan.FromSeconds(60), processes.Timeout);
        // the wait names the process by its id and start time: a reused id is never taken for it
        Assert.Equal((4000, process.StartedUtc), processes.Waited);
        Assert.Equal("process 4000 still runs 60 s after the stop", failure.Message);
    }

    private Task DriveAsync(Func<Task> start)
    {
        return FakeClockDrive.DriveAsync(start, _fake.Time, HubService.StopPoll, MaxTicks);
    }
}

file sealed class StuckStop(IServiceControl inner) : IServiceControl
{
    private int _queries;

    public int Queries => Volatile.Read(ref _queries);

    public ServiceFacts? Query(string name)
    {
        Interlocked.Increment(ref _queries);
        return inner.Query(name);
    }

    public void Create(ServiceDefinition definition, ReadOnlySpan<char> password)
    {
        inner.Create(definition, password);
    }

    public void SetImagePath(string name, string imagePath)
    {
        inner.SetImagePath(name, imagePath);
    }

    public void SetDelayedAutoStart(string name)
    {
        inner.SetDelayedAutoStart(name);
    }

    public void SetFailureActions(string name, FailureActions actions)
    {
        inner.SetFailureActions(name, actions);
    }

    public void Start(string name)
    {
        inner.Start(name);
    }

    public void Stop(string name)
    {
    }

    public void Delete(string name)
    {
        inner.Delete(name);
    }
}

file sealed class TimedPipes(PipeServerFacts? server) : IPipes
{
    public TimeSpan? ConnectTimeout { get; private set; }

    public bool Exists(string name)
    {
        return true;
    }

    public Task<PipeServerFacts?> ProbeAsync(string name, TimeSpan connectTimeout, CancellationToken ct)
    {
        ConnectTimeout = connectTimeout;
        return Task.FromResult(server);
    }
}

file sealed class TimedExit(IProcesses inner) : IProcesses
{
    public TimeSpan? Timeout { get; private set; }

    public (int Id, DateTimeOffset StartedUtc)? Waited { get; private set; }

    public CurrentProcess Current()
    {
        return inner.Current();
    }

    public ProcessFacts? Find(int id)
    {
        return inner.Find(id);
    }

    public IReadOnlyList<ProcessFacts> Running()
    {
        return inner.Running();
    }

    public Task<bool> WaitForExitAsync(int id, DateTimeOffset startedUtc, TimeSpan timeout, CancellationToken ct)
    {
        (Waited, Timeout) = ((id, startedUtc), timeout);
        return inner.WaitForExitAsync(id, startedUtc, timeout, ct);
    }

    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken ct)
    {
        return inner.RunAsync(request, ct);
    }
}
