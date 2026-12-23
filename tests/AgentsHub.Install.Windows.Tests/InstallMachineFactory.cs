using System.Runtime.Versioning;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>A machine of the adapters this project tests and no other.</summary>
[SupportedOSPlatform("windows")]
internal static class InstallMachineFactory
{
    public static InstallMachine Create()
    {
        // null! on purpose, never read: the code under test uses access lists, links and files only; a call to a service, an
        // account, the event log, a process, a pipe or the registry must fail the test, never reach this PC
        return new InstallMachine(null!, null!, new WindowsAccessControl(), new WindowsLinks(), null!, null!,
            new WindowsFiles(), null!, null!, TimeProvider.System);
    }
}
