using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Tests.Fakes.Plan;

/// <summary>Would remove every arranged version directory that is neither kept nor the next current.</summary>
internal sealed class FakeRetentionPreview : IRetentionPreview
{
    public List<string> VersionDirs { get; } = [];

    public Exception? Failure { get; set; }

    public IReadOnlyList<string> DryRun(string binDir, string version, IReadOnlyList<string> keep, int retain,
        string nextCurrent)
    {
        if (Failure is not null)
            throw Failure;
        return
        [
            .. VersionDirs
                .Where(d => !keep.Contains(d, StringComparer.OrdinalIgnoreCase) &&
                            !string.Equals(d, nextCurrent, StringComparison.OrdinalIgnoreCase))
                .Select(d => $"would remove {d}"),
        ];
    }
}
