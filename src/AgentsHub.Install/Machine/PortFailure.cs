using System.ComponentModel;
using System.Security;

namespace AgentsHub.Install.Machine;

/// <summary>
///     The failures a machine port call reports; the registry's access denial is a <see cref="SecurityException" />, the
///     adapters throw <see cref="Win32Exception" />. A cancellation is never one.
/// </summary>
public static class PortFailure
{
    public static bool Is(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or SecurityException or Win32Exception or InvalidOperationException;
    }
}
