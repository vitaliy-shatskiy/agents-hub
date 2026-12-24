using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentsHub.Install.Windows;

/// <summary>
///     Local user writes (netapi32). A password is a pointer to a zero-terminated UTF-16 buffer outside managed memory
///     (<see cref="PasswordBuffer" />), never a string.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class LocalUserWrites
{
    private const int NerrSuccess = 0;

    /// <summary>Sets the flags of <c>New-LocalUser -PasswordNeverExpires -UserMayNotChangePassword</c>.</summary>
    public static void Add(string name, string description, IntPtr password)
    {
        var info = new NativeMethods.UserInfo1
        {
            Name = Marshal.StringToHGlobalUni(name),
            Password = password,
            Privilege = NativeMethods.UserPrivUser,
            Comment = Marshal.StringToHGlobalUni(description),
            Flags = NativeMethods.Script | NativeMethods.NormalAccount | NativeMethods.DontExpirePassword |
                    NativeMethods.PasswordCannotChange,
        };
        try
        {
            Check(NativeMethods.NetUserAdd(null, 1, ref info, out _), $"NetUserAdd {name}");
        }
        finally
        {
            Marshal.FreeHGlobal(info.Name);
            Marshal.FreeHGlobal(info.Comment);
        }
    }

    /// <summary>The buffer as in <see cref="Add" />.</summary>
    public static void SetPassword(string name, IntPtr password)
    {
        var info = new NativeMethods.UserInfo1003 { Password = password };
        Check(NativeMethods.NetUserSetInfo(null, name, 1003, ref info, out _), $"NetUserSetInfo {name}");
    }

    public static void Delete(string name)
    {
        Check(NativeMethods.NetUserDel(null, name), $"NetUserDel {name}");
    }

    private static void Check(int status, string call)
    {
        if (status != NerrSuccess)
            throw new Win32Exception(status, $"{call}: {status}");
    }

    private static class NativeMethods
    {
        public const uint Script = 0x1, PasswordCannotChange = 0x40, NormalAccount = 0x200, DontExpirePassword = 0x10000; // UF_*
        public const uint UserPrivUser = 1;

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int NetUserAdd(string? serverName, int level, ref UserInfo1 buffer, out int parameterError);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int NetUserSetInfo(string? serverName, string userName, int level, ref UserInfo1003 buffer,
            out int parameterError);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int NetUserDel(string? serverName, string userName);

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
        public struct UserInfo1003
        {
            public IntPtr Password;
        }
    }
}
