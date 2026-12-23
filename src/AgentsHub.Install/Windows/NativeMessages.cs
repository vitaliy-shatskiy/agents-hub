using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentsHub.Install.Windows;

[SupportedOSPlatform("windows")]
internal static class NativeMessages
{
    public const uint SettingChange = 0x001A;
    public const uint AbortIfHung = 0x0002;

    public static readonly IntPtr Broadcast = 0xFFFF;

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode, SetLastError = true,
        ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, string lParam, uint flags,
        uint timeoutMs, out IntPtr result);
}
