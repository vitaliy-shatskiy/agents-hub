using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace AgentsHub.Contracts.Windows;

/// <summary>
///     Read-only local-user queries (netapi32) about this PC: its account domain, a local user's enabled flag and
///     description, and Administrators membership.
/// </summary>
[SupportedOSPlatform("windows")]
public static class LocalUsers
{
    private const int NerrSuccess = 0;
    private const string AdministratorsSid = "S-1-5-32-544";

    private static readonly Lazy<SecurityIdentifier?> Domain = new(ReadMachineDomain);

    /// <summary>
    ///     This PC's own account domain (the SID its local accounts' SIDs extend), read from its own account database by
    ///     <c>NetUserModalsGet</c> level 2; null when it cannot be read.
    /// </summary>
    public static SecurityIdentifier? MachineDomain => Domain.Value;

    /// <summary>
    ///     A local user's enabled flag and description by a read-only <c>NetUserGetInfo</c> (level 1); null when the name
    ///     is no user of this machine or the read is refused.
    /// </summary>
    public static (bool Enabled, string Description)? Info(string userName)
    {
        if (NativeMethods.NetUserGetInfo(null, userName, 1, out var buffer) != NerrSuccess)
            return null;
        try
        {
            var info = Marshal.PtrToStructure<NativeMethods.UserInfo1>(buffer);
            return ((info.Flags & NativeMethods.AccountDisabled) == 0, Marshal.PtrToStringUni(info.Comment) ?? "");
        }
        finally
        {
            _ = NativeMethods.NetApiBufferFree(buffer);
        }
    }

    /// <summary>Whether <paramref name="sid" /> is a direct member of the local Administrators group (<c>NetLocalGroupGetMembers</c> level 0).</summary>
    public static bool InAdministrators(SecurityIdentifier sid)
    {
        ArgumentNullException.ThrowIfNull(sid);
        var group = new SecurityIdentifier(AdministratorsSid).Translate(typeof(NTAccount)).Value;
        var slash = group.LastIndexOf('\\', StringComparison.Ordinal);
        Check(NativeMethods.NetLocalGroupGetMembers(null, group[(slash + 1)..], 0, out var buffer, -1, out var read,
            out _, IntPtr.Zero), $"NetLocalGroupGetMembers {group}");
        try
        {
            for (var i = 0; i < read; i++)
            {
                var member = Marshal.ReadIntPtr(buffer, i * IntPtr.Size);
                if (new SecurityIdentifier(member) == sid)
                    return true;
            }

            return false;
        }
        finally
        {
            _ = NativeMethods.NetApiBufferFree(buffer);
        }
    }

    private static void Check(int status, string call)
    {
        if (status != NerrSuccess)
            throw new Win32Exception(status, $"{call}: {status}");
    }

    private static SecurityIdentifier? ReadMachineDomain()
    {
        if (NativeMethods.NetUserModalsGet(null, 2, out var buffer) != NerrSuccess)
        {
            Trace.TraceWarning("this PC's account domain could not be read; no account SID is named");
            return null;
        }

        try
        {
            var info = Marshal.PtrToStructure<NativeMethods.UserModalsInfo2>(buffer);
            return info.DomainId == IntPtr.Zero ? null : new SecurityIdentifier(info.DomainId);
        }
        finally
        {
            _ = NativeMethods.NetApiBufferFree(buffer);
        }
    }

    private static class NativeMethods
    {
        public const uint AccountDisabled = 0x2; // UF_ACCOUNTDISABLE

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int NetUserGetInfo(string? serverName, string userName, int level, out IntPtr buffer);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int NetUserModalsGet(string? serverName, int level, out IntPtr buffer);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int NetLocalGroupGetMembers(string? serverName, string groupName, int level,
            out IntPtr buffer, int preferredMaximumLength, out int entriesRead, out int totalEntries, IntPtr resume);

        [DllImport("netapi32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int NetApiBufferFree(IntPtr buffer);

        [StructLayout(LayoutKind.Sequential)]
        public struct UserInfo1
        {
            public IntPtr Name;
            public IntPtr Password;
            public uint PasswordAge;
            public uint Privilege;
            public IntPtr HomeDirectory;
            public IntPtr Comment;
            public uint Flags;
            public IntPtr ScriptPath;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct UserModalsInfo2
        {
            public IntPtr DomainName;
            public IntPtr DomainId;
        }
    }
}
