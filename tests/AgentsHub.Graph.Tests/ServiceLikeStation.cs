using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.Graph.Indexing;
using Microsoft.Win32.SafeHandles;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     A window station and desktop like a session-0 service's: the access list admits the test's account alone, no
///     AppContainer. <see cref="Run" /> runs code as a process living there.
/// </summary>
/// <remarks>
///     Creating a station takes an administrator: unelevated, <see cref="Create" /> skips the test. The switch is
///     process-wide, so tests using it belong to <see cref="StationSwitchRunsAlone" />.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class ServiceLikeStation : IDisposable
{
    private readonly byte[] _security;
    private IntPtr _station, _desktop;

    private ServiceLikeStation(IntPtr station, byte[] security, string name)
    {
        (_station, _security, Name) = (station, security, name);
    }

    public string Name { get; }

    public void Dispose()
    {
        if (_desktop != IntPtr.Zero)
            NativeMethods.CloseDesktop(_desktop);
        if (_station != IntPtr.Zero)
            NativeMethods.CloseWindowStation(_station);
        (_desktop, _station) = (IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>
    ///     Skips unless elevated. With <paramref name="sealedAccess" /> nobody may change its access list, the owner
    ///     included.
    /// </summary>
    public static ServiceLikeStation Create(bool sealedAccess = false)
    {
        using (var identity = WindowsIdentity.GetCurrent())
        {
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                Assert.Skip("naming a window station takes an elevated run");
        }

        var name = "AgentsHub.tests." + Guid.NewGuid().ToString("N")[..12];
        var security = OwnAccountOnly(sealedAccess);
        var station = WithAttributes(security, attributes =>
            NativeMethods.CreateWindowStationW(name, NativeMethods.CreateOnly, NativeMethods.StationAllAccess,
                attributes));
        if (station == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateWindowStation " + name);
        return new ServiceLikeStation(station, security, name);
    }

    /// <summary>On a thread whose desktop is the station's.</summary>
    public void Run(Action action)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            lock (ChildStarts.Gate)
            {
                var own = NativeMethods.GetProcessWindowStation();
                if (!NativeMethods.SetProcessWindowStation(_station))
                {
                    failed = new Win32Exception(Marshal.GetLastPInvokeError(), "SetProcessWindowStation");
                    return;
                }

                try
                {
                    if (_desktop == IntPtr.Zero)
                        _desktop = WithAttributes(_security, attributes =>
                            NativeMethods.CreateDesktopW("Default", IntPtr.Zero, IntPtr.Zero, 0,
                                NativeMethods.DesktopAllAccess, attributes));
                    if (_desktop == IntPtr.Zero || !NativeMethods.SetThreadDesktop(_desktop))
                        throw new Win32Exception(Marshal.GetLastPInvokeError(), "the station's desktop");
                    action();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    failed = ex; // rethrown on the test's thread below
                }
                finally
                {
                    NativeMethods.SetProcessWindowStation(own);
                }
            }
        });
        thread.Start();
        thread.Join();
        if (failed is not null)
            throw new InvalidOperationException("the run in the service-like station failed", failed);
    }

    /// <summary>The station's access list as the system holds it.</summary>
    public RawAcl Access()
    {
        using var handle = new SafeWaitHandle(_station, false); // a view of the handle this one owns
        return GitDesktop.Dacl(handle);
    }

    private static byte[] OwnAccountOnly(bool sealedAccess)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!; // a Windows identity always has a user SID
        var dacl = new DiscretionaryAcl(false, false, 2);
        // GENERIC_ALL; sealed: every station and desktop right, no standard right (no WRITE_DAC), for its owner as well
        var rights = sealedAccess ? 0x37F : 0x10000000;
        dacl.AddAccess(AccessControlType.Allow, user, rights, InheritanceFlags.None, PropagationFlags.None);
        if (sealedAccess)
            dacl.AddAccess(AccessControlType.Allow, new SecurityIdentifier("S-1-3-4"), rights, InheritanceFlags.None,
                PropagationFlags.None);
        var descriptor = new CommonSecurityDescriptor(false, false, ControlFlags.DiscretionaryAclPresent, user, null,
            null, dacl);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        return bytes;
    }

    private static IntPtr WithAttributes(byte[] security, Func<IntPtr, IntPtr> call)
    {
        var pinned = GCHandle.Alloc(security, GCHandleType.Pinned);
        var attributes = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.SecurityAttributes>());
        try
        {
            Marshal.StructureToPtr(new NativeMethods.SecurityAttributes
            {
                Length = Marshal.SizeOf<NativeMethods.SecurityAttributes>(),
                Descriptor = pinned.AddrOfPinnedObject()
            }, attributes, false);
            return call(attributes);
        }
        finally
        {
            Marshal.FreeHGlobal(attributes);
            pinned.Free();
        }
    }

    private static class NativeMethods
    {
        public const int CreateOnly = 1; // CWF_CREATE_ONLY
        public const uint StationAllAccess = 0x000F037F, DesktopAllAccess = 0x000F01FF;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr CreateWindowStationW(string name, int flags, uint access, IntPtr attributes);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, int flags, uint access,
            IntPtr attributes);

        [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr GetProcessWindowStation();

        [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessWindowStation(IntPtr station);

        [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetThreadDesktop(IntPtr desktop);

        [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseWindowStation(IntPtr station);

        /// <summary><c>SECURITY_ATTRIBUTES</c>.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct SecurityAttributes
        {
            public int Length;
            public IntPtr Descriptor;
            public int Inherit;
        }
    }
}
