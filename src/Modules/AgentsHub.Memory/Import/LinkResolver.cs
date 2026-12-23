namespace AgentsHub.Memory.Import;

public sealed record LinkTarget(string RealPath, string Slug, long OrgId);

/// <summary>What a <c>[[slug]]</c> resolved to: one card, several (ambiguous), or none (dangling).</summary>
public sealed record LinkResolution(string? Target, IReadOnlyList<string> Candidates)
{
    public bool IsResolved => Target is not null;
}

/// <summary>Resolves <c>[[slug]]</c> (D94) within its organisation: the card in the same real directory, else the only one with the slug.</summary>
/// <remarks>Several = ambiguous, none = dangling; never matched by similarity. Case is ignored.</remarks>
public static class LinkResolver
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static LinkResolution Resolve(string fromRealPath, long fromOrg, string slug,
        IReadOnlyList<LinkTarget> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var dir = Path.GetDirectoryName(fromRealPath);
        var named = cards
            .Where(c => c.OrgId == fromOrg && string.Equals(c.Slug, slug, StringComparison.OrdinalIgnoreCase)).ToList();
        var here = named.Where(c => string.Equals(Path.GetDirectoryName(c.RealPath), dir, PathComparison)).ToList();
        var candidates = (here.Count > 0 ? here : named).Select(c => c.RealPath).Order(StringComparer.Ordinal).ToList();
        return candidates.Count == 1 ? new LinkResolution(candidates[0], []) : new LinkResolution(null, candidates);
    }
}