using System.Runtime.InteropServices;

namespace AgentsHub.Hooks;

/// <summary>The machine's idle and total (kernel + user, all cores) CPU time in 100 ns units; default = not read.</summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct MachineTimes(long Idle, long Total);
