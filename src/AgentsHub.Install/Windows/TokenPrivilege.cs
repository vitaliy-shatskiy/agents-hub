using System.Runtime.InteropServices;

namespace AgentsHub.Install.Windows;

/// <summary><c>TOKEN_PRIVILEGES</c> with one <c>LUID_AND_ATTRIBUTES</c>.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct TokenPrivilege
{
    public int Count;
    public long Luid;
    public uint Attributes;
}
