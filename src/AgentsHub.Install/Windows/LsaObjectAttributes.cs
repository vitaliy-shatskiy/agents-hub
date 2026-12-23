using System.Runtime.InteropServices;

namespace AgentsHub.Install.Windows;

/// <summary><c>LSA_OBJECT_ATTRIBUTES</c> for <c>LsaOpenPolicy</c> (all zero but the length).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct LsaObjectAttributes
{
    public int Length;
    public IntPtr RootDirectory, ObjectName;
    public int Attributes;
    public IntPtr SecurityDescriptor, SecurityQualityOfService;
}
