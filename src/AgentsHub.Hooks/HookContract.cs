namespace AgentsHub.Hooks;

/// <summary>
///     The hook contract between this library and a host that compiles it in: the verbs, their event input, their output
///     and the hub rpcs they call. A host built from another contract version runs <c>aghub hook &lt;verb&gt;</c> instead.
/// </summary>
public static class HookContract
{
    /// <summary>
    ///     Raised on any change a host built from an older copy would get wrong: a verb added or removed, an event field read,
    ///     an output shape, a budget, an rpc or its request.
    /// </summary>
    public const int Version = 1;

    /// <summary><c>aghub hook contract</c>: prints <see cref="Version" /> and reads no event.</summary>
    public const string Verb = "contract";
}