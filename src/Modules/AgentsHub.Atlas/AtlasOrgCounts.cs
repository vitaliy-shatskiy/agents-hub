namespace AgentsHub.Atlas;

public sealed record AtlasOrgCounts(int Slots, int Added, int Removed, int Dropped, int AttrsChanged)
{
    public static AtlasOrgCounts Zero { get; } = new(0, 0, 0, 0, 0);

    public AtlasOrgCounts Plus(AtlasOrgCounts other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new AtlasOrgCounts(Slots + other.Slots, Added + other.Added, Removed + other.Removed,
            Dropped + other.Dropped, AttrsChanged + other.AttrsChanged);
    }
}
