namespace AgentsHub.Atlas;

/// <summary>
/// A generation with the counts of the scope's organisations; Problems and Notes show only to a scope that sees every
/// organisation the run touched. Counted false: its zeros are no numbers.
/// </summary>
public sealed record AtlasGenerationView(
    long Id,
    DateTimeOffset StartedAt,
    DateTimeOffset At,
    string By,
    int Slots,
    int Added,
    int Removed,
    int Dropped,
    int AttrsChanged,
    int Problems,
    int Notes,
    bool Counted,
    IReadOnlyList<AtlasView> Views,
    IReadOnlyList<long> CountedOrgIds)
{
    // the views are compared in order: a list alone compares by reference
    public bool Equals(AtlasGenerationView? other)
    {
        return other is not null && Id == other.Id && StartedAt == other.StartedAt && At == other.At &&
               string.Equals(By, other.By, StringComparison.Ordinal) && Slots == other.Slots && Added == other.Added && Removed == other.Removed &&
               Dropped == other.Dropped && AttrsChanged == other.AttrsChanged && Problems == other.Problems &&
               Notes == other.Notes && Counted == other.Counted && Views.SequenceEqual(other.Views) &&
               CountedOrgIds.SequenceEqual(other.CountedOrgIds);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Id, At, By, Slots, Added, Removed, Counted, Views.Count);
    }
}
