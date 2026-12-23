namespace AgentsHub.Install.Upgrade;

public enum SwapOutcome
{
    /// <summary>Verified, committed and open to the agents.</summary>
    Committed,

    /// <summary>Committed, but the open did not finish: the next run only opens.</summary>
    Unopened,

    /// <summary>Failed before the commit; the previous version serves again.</summary>
    RolledBack,

    /// <summary>Failed before the commit and the previous version does not serve; the journal is kept.</summary>
    Failed,
}
