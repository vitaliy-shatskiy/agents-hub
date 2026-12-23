namespace AgentsHub.Contracts;

/// <summary>
///     The directory the hub finds the caller's project from: <see cref="Envelope.ProjectDir" /> when the client set it
///     (its cwd is inside a linked git worktree), else <see cref="Envelope.Cwd" />. Only project lookup reads it.
/// </summary>
public static class EnvelopeProject
{
    public static string ProjectDirectory(this Envelope? e)
    {
        return e is null ? "" : string.IsNullOrWhiteSpace(e.ProjectDir) ? e.Cwd : e.ProjectDir;
    }
}