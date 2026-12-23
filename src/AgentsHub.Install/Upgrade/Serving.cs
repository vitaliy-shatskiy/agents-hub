namespace AgentsHub.Install.Upgrade;

/// <summary>What serves after a swap order ended.</summary>
public enum Serving
{
    /// <summary>Nothing verified serves; the service may be stopped.</summary>
    None,

    /// <summary>The previous version serves again and the journal is gone.</summary>
    Previous,

    /// <summary>Whatever is registered runs, not verified; the journal is kept.</summary>
    Unverified,

    /// <summary>The committed new version serves the agents' pipe.</summary>
    Next,

    /// <summary>A repair opened a committed swap an earlier run left closed.</summary>
    Opened,

    /// <summary>The swap is committed but not open to the agents: the next run only opens it.</summary>
    Unopened,

    /// <summary>A private registration with no journal: nothing was run.</summary>
    Blocked,

    /// <summary>The files of a finished swap were removed.</summary>
    Finished,

    /// <summary>The files of a finished swap could not be removed (a warning; the swap stands).</summary>
    Stuck,
}
