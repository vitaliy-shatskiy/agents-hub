using AgentsHub.Install.Machine;
using AgentsHub.TestSupport;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>One fake per port, all writing to one <see cref="CallLog" />.</summary>
internal sealed class FakeMachine
{
    public static readonly DateTimeOffset Start = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    public FakeMachine()
    {
        Services = new FakeServiceControl(Log);
        Accounts = new FakeAccounts(Log);
        AccessControl = new FakeAccessControl(Log);
        Links = new FakeLinks(Log);
        EventLog = new FakeEventLog(Log);
        Processes = new FakeProcesses(Log);
        Files = new FakeFiles(Log, Time);
        Pipes = new FakePipes(Log);
        Registry = new FakeRegistry(Log);
        Machine = new InstallMachine(Services, Accounts, AccessControl, Links, EventLog, Processes, Files, Pipes, Registry,
            Time);
    }

    public CallLog Log { get; } = new();

    public CountingClock Time { get; } = new(Start);

    public FakeServiceControl Services { get; }

    public FakeAccounts Accounts { get; }

    public FakeAccessControl AccessControl { get; }

    public FakeLinks Links { get; }

    public FakeEventLog EventLog { get; }

    public FakeProcesses Processes { get; }

    public FakeFiles Files { get; }

    public FakePipes Pipes { get; }

    public FakeRegistry Registry { get; }

    public InstallMachine Machine { get; }
}
