using AgentsHub.Graph.Indexing;

namespace AgentsHub.Atlas.Tests;

internal sealed class FakeCommitHistory : ICommitHistory
{
    public Dictionary<string, Dictionary<string, DateTimeOffset[]>> Repos { get; } =
        new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Broken { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<(string Repository, DateTimeOffset Since)> Asked { get; } = [];

    public bool TreeCut { get; set; }

    public Task<RepositoryCommits> CommitDaysAsync(string repository, DateTimeOffset since,
        IReadOnlyCollection<string> repositories, CancellationToken ct)
    {
        Asked.Add((repository, since));
        if (Broken.Contains(repository) || !Repos.TryGetValue(repository, out var files) ||
            !repositories.Contains(repository, StringComparer.Ordinal))
            return Task.FromResult(new RepositoryCommits(repository, since, [], false, 0,
                GitProcess.Unreadable(repository)));
        var listed = files.Select(f => (f.Key, At: f.Value.Where(a => a >= since).ToList())).Where(f => f.At.Count > 0)
            .Select(f => new FileCommits(f.Key, f.At.Max(),
                [.. f.At.Select(a => DateOnly.FromDateTime(a.UtcDateTime)).Distinct().Order()]))
            .OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        return Task.FromResult(new RepositoryCommits(repository, since, listed, false, 0, null, TreeCut));
    }
}
