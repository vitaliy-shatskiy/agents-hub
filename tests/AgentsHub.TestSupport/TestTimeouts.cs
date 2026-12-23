namespace AgentsHub.TestSupport;

/// <summary>
/// The one hang guard of the correctness tests: every wait for a signal, a poll or a child process is bounded by <see cref="Hang" />, never by a short literal a busy machine outruns.
/// A test of a deadline itself keeps its short limit on a fake clock and is listed in <c>FixedWaitLintTests</c>. Linked into AgentsHub.Cli.Tests, which does not reference this project.
/// </summary>
public static class TestTimeouts
{
    /// <summary>How long a correctness test waits for what must happen before it calls it a hang.</summary>
    public static readonly TimeSpan Hang = TimeSpan.FromSeconds(60);

    /// <summary>
    ///     The bound on a child process (aghub.exe) that itself waits up to <see cref="Hang" />: longer, so the child's own
    ///     message, not the kill, says what hung.
    /// </summary>
    public static readonly TimeSpan ProcessHang = Hang + TimeSpan.FromSeconds(30);
}
