namespace AgentsHub.Contracts;

/// <summary>The Atlas push's size, shared by the CLI, which refuses to send more, and the hub, which refuses to take more.</summary>
public static class AtlasPushLimits
{
    /// <summary>One push's bytes: under the transport's 4 MiB message cap, with room for the framing.</summary>
    public const int MaxRequestBytes = 4 * 1024 * 1024 - 64 * 1024;

    /// <summary>
    ///     The push format: 2 = slots carry node attributes and edges carry theirs. An older CLI sends none (0 on the wire)
    ///     and the hub refuses any lower format, which would remove the attribute rows it holds; a CLI sends no attributes
    ///     to a hub that answers no format.
    /// </summary>
    public const int Format = 2;
}