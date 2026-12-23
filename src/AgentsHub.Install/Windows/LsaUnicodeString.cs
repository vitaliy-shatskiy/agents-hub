using System.Runtime.InteropServices;

namespace AgentsHub.Install.Windows;

/// <summary><c>LSA_UNICODE_STRING</c>: lengths in bytes, the buffer not zero-terminated.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct LsaUnicodeString
{
    public ushort Length, MaximumLength;
    public IntPtr Buffer;
}
