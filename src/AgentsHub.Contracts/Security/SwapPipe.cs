namespace AgentsHub.Contracts.Security;

/// <summary>
///     The pipe of a swap-private start (config <c>Hub:Swap</c>): a new build serves only this name until the installer
///     commits the swap, so no agent reaches a build that is not verified yet.
/// </summary>
public static class SwapPipe
{
    /// <summary>The line of a service's <c>Environment</c> value that makes its start swap-private.</summary>
    public const string Setting = "Hub__Swap=";

    /// <summary>The swap pipe of the hub pipe <paramref name="pipeName" /> for the swap <paramref name="swapId" />.</summary>
    public static string Name(string pipeName, string swapId)
    {
        return $"{pipeName}.swap-{swapId}";
    }
}