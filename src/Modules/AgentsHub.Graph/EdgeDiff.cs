namespace AgentsHub.Graph;

/// <summary>
/// What a slot replacement changed. Stamp is the slot's stamp after the write; null when it holds nothing live or the
/// store cannot tell.
/// </summary>
/// <param name="Unchanged">Edges kept as they were, those whose line alone moved included (D166).</param>
/// <param name="AttrsChanged">Kept edges whose attributes changed; none of them is in Unchanged.</param>
public sealed record EdgeDiff(int Added, int Removed, int Unchanged, int AttrsChanged = 0)
{
    public string? Stamp { get; init; }

    /// <summary>Node attribute rows added, removed or rewritten. Not part of equality.</summary>
    public int NodeAttrsChanged { get; init; }

    /// <summary>
    ///     Nodes and kept edges moved to another organisation: a change of who reads them. Not part of equality.
    /// </summary>
    public int Reclassed { get; init; }

    /// <summary>Equal when they changed as much; the stamp is ignored.</summary>
    public bool Equals(EdgeDiff? other)
    {
        return other is not null && (Added, Removed, Unchanged, AttrsChanged) ==
            (other.Added, other.Removed, other.Unchanged, other.AttrsChanged);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Added, Removed, Unchanged, AttrsChanged);
    }
}
