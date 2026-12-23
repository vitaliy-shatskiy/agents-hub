namespace AgentsHub.Graph;

public sealed record ParsedSlot(string Origin, string SourcePath, int Edges, int Attrs = 0)
{
    /// <summary>The strictest organisation of the slot's live rows; 0 when the store does not say.</summary>
    public long OrgId { get; init; }

    /// <summary>Equal when they hold as much; the organisation is ignored.</summary>
    public bool Equals(ParsedSlot? other)
    {
        return other is not null && (Origin, SourcePath, Edges, Attrs) ==
            (other.Origin, other.SourcePath, other.Edges, other.Attrs);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Origin, SourcePath, Edges, Attrs);
    }
}
