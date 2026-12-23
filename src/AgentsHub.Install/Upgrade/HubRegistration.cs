using AgentsHub.Contracts.Security;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     One service registration as the swap journal keeps it. With a <c>Hub__Swap=</c> line it is swap-private: it serves
///     only its swap pipe.
/// </summary>
/// <param name="Dir">Null when the journal names no version directory.</param>
public sealed record HubRegistration(string BinPath, IReadOnlyList<string> Environment, string? Dir)
{
    public bool IsPrivate => IsPrivateLines(Environment);

    public static bool IsPrivateLines(IEnumerable<string> lines)
    {
        return lines.Any(l => l.StartsWith(SwapPipe.Setting, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Exactly one <c>Hub__Swap=</c> line, for <paramref name="id" />.</summary>
    public HubRegistration Private(string id)
    {
        return this with
        {
            Environment =
            [
                .. Environment.Where(l => l.Length > 0 && !l.StartsWith(SwapPipe.Setting, StringComparison.OrdinalIgnoreCase)),
                SwapPipe.Setting + id,
            ],
        };
    }

    /// <summary>The restore guard's compare: image case-insensitive, settings as ordinal sets.</summary>
    public bool SameAs(HubRegistration other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return string.Equals(BinPath, other.BinPath, StringComparison.OrdinalIgnoreCase) &&
               AsSet(Environment).SetEquals(AsSet(other.Environment));
    }

    private static HashSet<string> AsSet(IEnumerable<string> lines)
    {
        return new HashSet<string>(lines.Where(l => l.Length > 0), StringComparer.Ordinal);
    }
}
