using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace AgentsHub.Install.Windows;

[SupportedOSPlatform("windows")]
internal sealed class ServiceHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public ServiceHandle() : base(true)
    {
    }

    protected override bool ReleaseHandle()
    {
        return NativeServices.CloseServiceHandle(handle);
    }
}
