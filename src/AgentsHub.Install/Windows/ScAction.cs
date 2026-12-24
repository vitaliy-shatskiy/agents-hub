using System.Runtime.InteropServices;

namespace AgentsHub.Install.Windows;

/// <summary><c>SC_ACTION</c>: a type and its delay in milliseconds.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ScAction
{
    public int Type;
    public uint Delay;
}
