namespace AgentsHub.Graph.Domain;

public static class EdgeKinds
{
    /// <summary>A fact or card names a file, commit, task or card: the edge freshness follows (D95).</summary>
    public const string Cites = "cites";

    public const string LinksTo = "links-to";

    public const string Holds = "holds";

    /// <summary>A hook or script runs a script or tool (D84).</summary>
    public const string Runs = "runs";

    /// <summary>A skill, agent or rule names another item in its text (D84).</summary>
    public const string Names = "names";

    public const string References = "references";
    public const string Implements = "implements";

    /// <summary>A semantic link an agent adds with one command (D36).</summary>
    public const string Relates = "relates";

    /// <summary>Blocker to blocked: written by the task-link mirror only (D153).</summary>
    public const string Blocks = "blocks";
}
