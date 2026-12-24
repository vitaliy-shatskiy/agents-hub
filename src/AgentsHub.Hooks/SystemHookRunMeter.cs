using System.Runtime.InteropServices;

namespace AgentsHub.Hooks;

/// <summary>
///     <see cref="IHookRunMeter" /> on this process and machine: <c>GetProcessTimes</c> (start, CPU) and two
///     <c>GetSystemTimes</c> reads around the run (load). Two kernel calls, no process object; off Windows every figure
///     is null.
/// </summary>
public sealed class SystemHookRunMeter : IHookRunMeter
{
    private SystemHookRunMeter()
    {
    }

    public static SystemHookRunMeter Instance { get; } = new();

    public MachineTimes Begin()
    {
        return OperatingSystem.IsWindows() && NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user)
            ? new MachineTimes(idle, kernel + user)
            : default;
    }

    public HookRunSample End(MachineTimes begin)
    {
        if (!OperatingSystem.IsWindows())
            return new HookRunSample(null, null, null);
        double? load = null;
        // Kernel time includes idle time; a run shorter than a clock tick moves neither, and its load is unknown.
        if (begin.Total > 0 && NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user) &&
            kernel + user - begin.Total is > 0 and var total)
            load = Math.Clamp(100.0 * (total - (idle - begin.Idle)) / total, 0, 100);
        if (!NativeMethods.GetProcessTimes(NativeMethods.CurrentProcess, out var created, out _, out var pk,
                out var pu))
            return new HookRunSample(null, null, load);
        return new HookRunSample(DateTime.FromFileTimeUtc(created), (pk + pu) / 10_000.0, load);
    }

    private static class NativeMethods
    {
        /// <summary>The pseudo handle <c>GetCurrentProcess</c> returns: nothing to open or close.</summary>
        public static readonly IntPtr CurrentProcess = new(-1);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel,
            out long user);
    }
}
