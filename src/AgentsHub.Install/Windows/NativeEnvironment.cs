using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentsHub.Install.Windows;

[SupportedOSPlatform("windows")]
internal static class NativeEnvironment
{
    /// <summary>The longest value a variable can have, with its end.</summary>
    public const int MaxChars = 32768;

    /// <summary>No token: the system's variables only, none of a user's.</summary>
    public static readonly IntPtr MachineOnly = IntPtr.Zero;

    [DllImport("userenv.dll", EntryPoint = "ExpandEnvironmentStringsForUserW", CharSet = CharSet.Unicode, SetLastError = true,
        ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ExpandEnvironmentStringsForUser(IntPtr token, string source, [Out] char[] destination, uint size);
}
