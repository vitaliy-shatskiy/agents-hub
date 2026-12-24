namespace AgentsHub.Install.Machine;

/// <summary>The machine port: everything an install step may touch, and the clock its waits run on.</summary>
public sealed record InstallMachine(
    IServiceControl Services,
    IAccounts Accounts,
    IAccessControl AccessControl,
    ILinks Links,
    IEventLog EventLog,
    IProcesses Processes,
    IFiles Files,
    IPipes Pipes,
    IRegistry Registry,
    TimeProvider Time);
