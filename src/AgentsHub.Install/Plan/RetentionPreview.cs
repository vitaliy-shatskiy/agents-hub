using AgentsHub.Install.Retention;

namespace AgentsHub.Install.Plan;

/// <summary>The plan's retention seam over <see cref="BinRetention" />.</summary>
/// <remarks>Pattern: Adapter.</remarks>
public sealed class RetentionPreview(BinRetention retention) : IRetentionPreview
{
    public IReadOnlyList<string> DryRun(string binDir, string version, IReadOnlyList<string> keep, int retain, string nextCurrent)
    {
        return retention.DryRun(binDir, version, keep, retain, nextCurrent);
    }
}
