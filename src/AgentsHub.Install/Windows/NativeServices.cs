using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentsHub.Install.Windows;

[SupportedOSPlatform("windows")]
internal static class NativeServices
{
    public const uint ManagerConnect = 0x1, ManagerCreateService = 0x2;
    public const uint QueryConfig = 0x1, ChangeConfig = 0x2, QueryStatus = 0x4, Start = 0x10, Stop = 0x20, Delete = 0x10000;
    public const uint AllAccess = 0xF01FF;
    public const uint Win32OwnProcess = 0x10, AutoStart = 2, ErrorNormal = 1, NoChange = 0xFFFFFFFF;
    public const uint ControlStop = 1;
    public const uint ConfigDescription = 1, ConfigFailureActions = 2, ConfigDelayedAutoStart = 3;
    public const int ScActionRestart = 1;
    public const int ErrorServiceDoesNotExist = 1060;

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true,
        ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ServiceHandle OpenSCManager(string? machineName, string? databaseName, uint access);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true,
        ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ServiceHandle OpenService(ServiceHandle manager, string serviceName, uint access);

    /// <summary><paramref name="password" />: a zero-terminated UTF-16 buffer outside managed memory.</summary>
    [DllImport("advapi32.dll", EntryPoint = "CreateServiceW", CharSet = CharSet.Unicode, SetLastError = true,
        ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ServiceHandle CreateService(ServiceHandle manager, string serviceName, string displayName,
        uint access, uint serviceType, uint startType, uint errorControl, string binaryPathName, string? loadOrderGroup,
        IntPtr tagId, string? dependencies, string? serviceStartName, IntPtr password);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", CharSet = CharSet.Unicode, SetLastError = true,
        ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ChangeServiceConfig(ServiceHandle service, uint serviceType, uint startType,
        uint errorControl, string? binaryPathName, string? loadOrderGroup, IntPtr tagId, string? dependencies,
        string? serviceStartName, IntPtr password, string? displayName);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ChangeServiceConfig2(ServiceHandle service, uint infoLevel, IntPtr info);

    [DllImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool StartService(ServiceHandle service, uint argumentCount, IntPtr arguments);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ControlService(ServiceHandle service, uint control, out ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteService(ServiceHandle service);

    /// <summary>Level 0 (<c>SC_STATUS_PROCESS_INFO</c>): a <see cref="ServiceStatusProcess" />.</summary>
    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool QueryServiceStatusEx(ServiceHandle service, int infoLevel, out ServiceStatusProcess buffer,
        int bufferSize, out int bytesNeeded);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseServiceHandle(IntPtr handle);
}
