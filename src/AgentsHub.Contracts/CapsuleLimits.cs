namespace AgentsHub.Contracts;

/// <summary>Capsule sizes shared by the hub, which builds capsules, and the hook, which may print a cached one marked stale (D58).</summary>
public static class CapsuleLimits
{
    /// <summary>The hard cap of what reaches the context, in characters (D58).</summary>
    public const int Cap = 3000;

    /// <summary>Room a session-start capsule leaves for the hook's one-line <c>stale:</c> prefix.</summary>
    public const int StaleReserve = 80;
}