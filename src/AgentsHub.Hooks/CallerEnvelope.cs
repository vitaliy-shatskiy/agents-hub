using AgentsHub.Contracts;

namespace AgentsHub.Hooks;

/// <summary>
///     The caller's provenance: session <c>CLAUDE_CODE_SESSION_ID</c>, account = the leaf directory of
///     <c>CLAUDE_CONFIG_DIR</c> (none: <c>default</c>), agent <c>AI_AGENT</c> (none: <c>owner</c>) and the working
///     directory. Inside a linked git worktree, <see cref="Envelope.ProjectDir" /> is the same place in the main checkout
///     (<see cref="WorktreeCheckouts" />), whose project the hub knows.
/// </summary>
public static class CallerEnvelope
{
    public static Envelope FromEnvironment(Func<string, string?> env, string cwd)
    {
        var e = new Envelope
        {
            Session = Known(env("CLAUDE_CODE_SESSION_ID")) ?? "",
            Account = Leaf(env("CLAUDE_CONFIG_DIR")) ?? "default",
            Agent = Known(env("AI_AGENT")) ?? "owner",
            Cwd = cwd
        };
        if (WorktreeCheckouts.MainCheckoutPath(cwd) is var main && !string.Equals(main, cwd, StringComparison.Ordinal))
            e.ProjectDir = main;
        return e;
    }

    private static string? Known(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? Leaf(string? dir)
    {
        return Known(dir) is { } d ? Known(Path.GetFileName(d.TrimEnd('\\', '/'))) : null;
    }
}