namespace AgentsHub.Hooks;

/// <summary>What the upgrade's swap journal says: the states <c>aghub install</c> reads it in (the Install library's swap journal reader).</summary>
public enum SwapJournalState
{
    /// <summary>No journal: no upgrade is inside its swap.</summary>
    None,

    /// <summary>The swap the journal names was committed; only its files are left.</summary>
    Finished,

    /// <summary>A run stopped inside the swap: the registration may be the unverified build.</summary>
    Cut,

    /// <summary>The journal, or its mark, could not be read.</summary>
    Unreadable
}