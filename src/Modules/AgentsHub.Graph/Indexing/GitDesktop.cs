using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using static AgentsHub.Graph.Indexing.Win32Failure;

namespace AgentsHub.Graph.Indexing;

/// <summary>
/// The desktop of a GitContainer in the hub's own window station, usable only by the hub's account and that
/// container: a service's desktop admits no AppContainer. The access list is set at creation and read back; a
/// different one fails the start. The station gets an entry for the container only when none admits it.
/// Made once per container, since naming a new window station needs an administrator.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class GitDesktop
{
    /// <summary>
    ///     Station rights: read attributes, enumerate, global atoms; no clipboard, screen or desktop creation.
    /// </summary>
    public const int StationRights = 0x0001 | 0x0002 | 0x0020 | 0x0100 | 0x00020000;

    /// <summary>Desktop rights git's DLL start needs, measured: without write objects it dies (0xC0000142).</summary>
    public const int DesktopRights = 0x0001 | 0x0040 | 0x0080 | 0x00020000;

    /// <summary>The hub account's rights on the desktop (DESKTOP_ALL_ACCESS).</summary>
    public const int DesktopAllAccessMask = 0x000F01FF;

    /// <summary>ALL APPLICATION PACKAGES: an entry for it already admits every container.</summary>
    private static readonly SecurityIdentifier AllPackages = new("S-1-15-2-1");

    /// <summary>One station change at a time, so no entry is lost.</summary>
    private static readonly Lock StationGate = new();

    private readonly DesktopHandle _handle;

    private GitDesktop(DesktopHandle handle, string path)
    {
        (_handle, Path) = (handle, path);
    }

    /// <summary>station\desktop, as STARTUPINFO.lpDesktop takes it.</summary>
    public string Path { get; }

    /// <summary>
    ///     Makes the container's desktop; throws Win32Exception when it cannot or its access list differs.
    /// </summary>
    public static GitDesktop Create(SecurityIdentifier container)
    {
        var stationName = ObjectName(ProcessStation());
        AdmitToStation(stationName, container);

        var desktopName = "AgentsHub.Git." + Guid.NewGuid().ToString("N");
        var security = SecurityFor(container);
        var pinned = GCHandle.Alloc(security, GCHandleType.Pinned);
        DesktopHandle? handle = null;
        try
        {
            var attributes = new NativeMethods.SecurityAttributes
            {
                Length = Marshal.SizeOf<NativeMethods.SecurityAttributes>(),
                Descriptor = pinned.AddrOfPinnedObject()
            };
            handle = NativeMethods.CreateDesktopW(desktopName, IntPtr.Zero, IntPtr.Zero, 0,
                NativeMethods.DesktopCreateWindow | NativeMethods.DesktopReadObjects | NativeMethods.DesktopWriteObjects |
                NativeMethods.ReadControl, ref attributes);
            if (handle.IsInvalid)
                throw Failed("CreateDesktop " + desktopName);
            var path = string.Join('\\', stationName, desktopName);
            if (!Admits(Dacl(handle), container))
                throw new Win32Exception(5, $"the desktop {path} carries another access list: nothing is started");
            var desktop = new GitDesktop(handle, path);
            handle = null; // the desktop owns it now
            return desktop;
        }
        finally
        {
            handle?.Dispose();
            pinned.Free();
        }
    }

    public RawAcl Access()
    {
        return Dacl(_handle);
    }

    /// <summary>Exactly the hub's account and the container.</summary>
    private static bool Admits(RawAcl acl, SecurityIdentifier container)
    {
        var entries = acl.Cast<GenericAce>().ToList();
        return entries.Count == 2
               && entries.All(e => e is CommonAce { AceQualifier: AceQualifier.AccessAllowed, AceFlags: AceFlags.None })
               && entries.Cast<CommonAce>().Any(e => e.SecurityIdentifier == Account() &&
                                                     e.AccessMask == DesktopAllAccessMask)
               && entries.Cast<CommonAce>().Any(e => e.SecurityIdentifier == container &&
                                                     e.AccessMask == DesktopRights);
    }

    private static byte[] SecurityFor(SecurityIdentifier container)
    {
        // P: no inherited entries
        var sddl = string.Create(CultureInfo.InvariantCulture,
            $"D:P(A;;0x{DesktopAllAccessMask:X};;;{Account().Value})(A;;0x{DesktopRights:X};;;{container.Value})");
        var descriptor = new RawSecurityDescriptor(sddl);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        return bytes;
    }

    private static SecurityIdentifier Account()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User ?? throw new InvalidOperationException("the hub's account has no SID");
    }

    /// <summary>Adds the container's entry unless one already admits it.</summary>
    private static void AdmitToStation(string stationName, SecurityIdentifier container)
    {
        lock (StationGate)
        {
            using var station = NativeMethods.OpenWindowStationW(stationName, false,
                NativeMethods.ReadControl | NativeMethods.WriteDac);
            if (station.IsInvalid)
                throw Failed("OpenWindowStation " + stationName);
            var acl = Dacl(station);
            if (acl.Cast<GenericAce>().OfType<CommonAce>().Any(e =>
                    e.AceQualifier == AceQualifier.AccessAllowed && !e.IsInherited &&
                    (e.AceFlags & AceFlags.InheritOnly) == AceFlags.None &&
                    (e.SecurityIdentifier == container || e.SecurityIdentifier == AllPackages) &&
                    (e.AccessMask & StationRights) == StationRights))
                return;
            acl.InsertAce(acl.Count, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, StationRights, container,
                false, null));
            var bytes = new byte[acl.BinaryLength];
            acl.GetBinaryForm(bytes, 0);
            var result = NativeMethods.SetSecurityInfo(station, NativeMethods.WindowObject,
                NativeMethods.DaclInformation, IntPtr.Zero, IntPtr.Zero, bytes, IntPtr.Zero);
            if (result != 0)
                throw new Win32Exception(result, $"SetSecurityInfo {stationName}: error {result}");
        }
    }

    public static RawAcl StationAccess()
    {
        using var station = NativeMethods.OpenWindowStationW(ObjectName(ProcessStation()), false,
            NativeMethods.ReadControl);
        return station.IsInvalid ? throw Failed("OpenWindowStation") : Dacl(station);
    }

    private static IntPtr ProcessStation()
    {
        var station = NativeMethods.GetProcessWindowStation(); // the process's own: never closed
        return station == IntPtr.Zero ? throw Failed("GetProcessWindowStation") : station;
    }

    internal static RawAcl Dacl(SafeHandle handle)
    {
        var result = NativeMethods.GetSecurityInfo(handle, NativeMethods.WindowObject, NativeMethods.DaclInformation,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out var descriptor);
        if (result != 0)
            throw new Win32Exception(result, $"GetSecurityInfo: error {result}");
        try
        {
            var bytes = new byte[NativeMethods.GetSecurityDescriptorLength(descriptor)];
            Marshal.Copy(descriptor, bytes, 0, bytes.Length);
            return new RawSecurityDescriptor(bytes, 0).DiscretionaryAcl ?? new RawAcl(GenericAcl.AclRevision, 0);
        }
        finally
        {
            NativeMethods.LocalFree(descriptor);
        }
    }

    private static string ObjectName(IntPtr handle)
    {
        NativeMethods.GetUserObjectInformationW(handle, NativeMethods.ObjectNameIndex, null, 0, out var needed);
        var buffer = new char[needed / 2 + 1];
        if (!NativeMethods.GetUserObjectInformationW(handle, NativeMethods.ObjectNameIndex, buffer, buffer.Length * 2,
                out needed))
            throw Failed("GetUserObjectInformation");
        return new string(buffer, 0, Math.Max(0, needed / 2 - 1));
    }

    private sealed class DesktopHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public DesktopHandle() : base(true)
        {
        }

        protected override bool ReleaseHandle()
        {
            return NativeMethods.CloseDesktop(handle);
        }
    }

    private sealed class StationHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public StationHandle() : base(true)
        {
        }

        protected override bool ReleaseHandle()
        {
            return NativeMethods.CloseWindowStation(handle);
        }
    }

    private static class NativeMethods
    {

        public const uint DesktopReadObjects = 0x0001,
            DesktopCreateWindow = 0x0002,
            DesktopWriteObjects = 0x0080,
            ReadControl = 0x00020000,
            WriteDac = 0x00040000,
            DaclInformation = 0x00000004;

        public const int WindowObject = 7, ObjectNameIndex = 2; // SE_WINDOW_OBJECT, UOI_NAME

        [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr GetProcessWindowStation();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetUserObjectInformationW(IntPtr handle, int index, [Out] char[]? buffer, int length,
            out int needed);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern StationHandle OpenWindowStationW(string name,
            [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern DesktopHandle CreateDesktopW(string name, IntPtr device, IntPtr mode, int flags,
            uint access, ref SecurityAttributes attributes);

        [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseWindowStation(IntPtr station);

        [DllImport("advapi32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int GetSecurityInfo(SafeHandle handle, int type, uint information, IntPtr owner,
            IntPtr group, IntPtr dacl, IntPtr sacl, out IntPtr descriptor);

        [DllImport("advapi32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int SetSecurityInfo(SafeHandle handle, int type, uint information, IntPtr owner,
            IntPtr group, byte[] dacl, IntPtr sacl);

        [DllImport("advapi32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int GetSecurityDescriptorLength(IntPtr descriptor);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr LocalFree(IntPtr memory);

        [StructLayout(LayoutKind.Sequential)]
        public struct SecurityAttributes
        {
            public int Length;
            public IntPtr Descriptor;
            public int Inherit;
        }
    }
}
