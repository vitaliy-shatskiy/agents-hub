using System.Runtime.Versioning;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Windows;

/// <summary>The machine port on this PC.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsMachine
{
    public static InstallMachine Create()
    {
        var time = TimeProvider.System;
        return new InstallMachine(new WindowsServiceControl(), new WindowsAccounts(), new WindowsAccessControl(),
            new WindowsLinks(), new WindowsEventLog(), new WindowsProcesses(time), new WindowsFiles(),
            new WindowsPipes(), new WindowsRegistry(), time);
    }
}
