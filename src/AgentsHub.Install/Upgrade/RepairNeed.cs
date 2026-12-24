namespace AgentsHub.Install.Upgrade;

/// <summary>What a run must do about the swap an earlier run left.</summary>
public enum RepairNeed
{
    /// <summary>No journal, or a finished one whose files only need removing.</summary>
    Nothing,

    /// <summary>A cut or unreadable journal: put the previous build back, then end the run.</summary>
    Repair,

    /// <summary>A committed swap left private or stopped: only open it, then end the run.</summary>
    Open,

    /// <summary>A private registration with no journal: run nothing.</summary>
    Blocked,
}
