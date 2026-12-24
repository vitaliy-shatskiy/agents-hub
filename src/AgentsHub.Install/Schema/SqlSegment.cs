using System.Runtime.InteropServices;

namespace AgentsHub.Install.Schema;

/// <summary>One part of a SQL text: its kind, where it starts and how long it is.</summary>
/// <param name="Kind">What the part is.</param>
/// <param name="Start">The index of its first character.</param>
/// <param name="Length">Quotes and comment marks included.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SqlSegment(SqlSegmentKind Kind, int Start, int Length);
