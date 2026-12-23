using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Flip;

/// <summary>
///     Asks the installed hub <c>aghub memory flipped --dir &lt;directory&gt;</c>: exit 0 = not flipped, 3 = still flipped,
///     anything else proves nothing. May throw when the CLI cannot be run.
/// </summary>
public delegate Task<ProcessResult> FlipAsk(string directory, CancellationToken ct);
