using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentsHub.Install.Windows;

/// <summary>
///     Enables once per process the privileges an owner write needs, as <c>icacls /setowner</c> does. A privilege the token
///     does not hold stays off and the write fails with access denied.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Privileges
{
    private static readonly string[] OwnerWrites = ["SeRestorePrivilege", "SeBackupPrivilege", "SeTakeOwnershipPrivilege"];
    private static readonly Lazy<bool> Enabled = new(EnableOwnerWrites);

    public static void EnsureOwnerWrites()
    {
        _ = Enabled.Value;
    }

    private static bool EnableOwnerWrites()
    {
        if (!NativeSecurity.OpenProcessToken(NativeSecurity.GetCurrentProcess(),
                NativeSecurity.TokenAdjustPrivileges | NativeSecurity.TokenQuery, out var token))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "OpenProcessToken");
        using (token)
        {
            foreach (var name in OwnerWrites)
            {
                if (!NativeSecurity.LookupPrivilegeValue(null, name, out var luid))
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), $"LookupPrivilegeValue {name}");
                var state = new TokenPrivilege
                { Count = 1, Luid = luid, Attributes = NativeSecurity.PrivilegeEnabled };
                // ERROR_NOT_ALL_ASSIGNED (a privilege the token lacks) also returns true: the write reports the refusal
                if (!NativeSecurity.AdjustTokenPrivileges(token, false, ref state, 0, IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), $"AdjustTokenPrivileges {name}");
            }
        }

        return true;
    }
}
