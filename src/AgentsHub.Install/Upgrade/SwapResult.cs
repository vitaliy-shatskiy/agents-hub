namespace AgentsHub.Install.Upgrade;

/// <summary>How a swap order ended.</summary>
/// <param name="Next">Set only when a repair opened a committed swap.</param>
public sealed record SwapResult(bool Running, Serving Serving, IReadOnlyList<string> Lines, HubRegistration? Next = null);
