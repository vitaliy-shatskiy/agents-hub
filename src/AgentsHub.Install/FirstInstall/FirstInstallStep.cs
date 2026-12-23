namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     One step of the first install: its name (the <c>FAILED step '&lt;name&gt;'</c> line), the probe of every object it may
///     make (written to the journal as its intent before it runs), and the step itself, which returns null or why it failed.
/// </summary>
internal sealed record FirstInstallStep(
    string Name,
    Func<FirstInstallRun, IReadOnlyList<JournalObject>> Probe,
    Func<FirstInstallRun, CancellationToken, Task<string?>> RunAsync)
{
    /// <summary>A step that makes nothing: its intent records no object.</summary>
    public static IReadOnlyList<JournalObject> Nothing(FirstInstallRun run)
    {
        return [];
    }
}
