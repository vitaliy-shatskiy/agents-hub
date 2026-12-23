using System.Runtime.InteropServices;

namespace AgentsHub.Install.Windows;

/// <summary><c>SERVICE_FAILURE_ACTIONSW</c>: reset period in seconds; null reboot message and command stay unchanged.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ServiceFailureActions
{
    public uint ResetPeriod;
    public IntPtr RebootMessage;
    public IntPtr Command;
    public uint ActionCount;
    public IntPtr Actions;
}
