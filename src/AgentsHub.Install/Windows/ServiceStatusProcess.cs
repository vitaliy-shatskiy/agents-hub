using System.Runtime.InteropServices;

namespace AgentsHub.Install.Windows;

[StructLayout(LayoutKind.Sequential)]
internal struct ServiceStatusProcess
{
    public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint,
        WaitHint, ProcessId, ServiceFlags;
}
