using System.Runtime.InteropServices;

namespace AgentsHub.Install.Windows;

/// <summary><c>SECURITY_ATTRIBUTES</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SecurityAttributes
{
    public int Length;
    public IntPtr Descriptor;
    public int InheritHandle;
}
