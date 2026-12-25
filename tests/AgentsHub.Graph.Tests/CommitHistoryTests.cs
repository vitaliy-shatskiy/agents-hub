using System.Globalization;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>The commit listing and the head of a repository, as the real git answers them; skipped without git. The rules over its lines: <see cref="CommitLinesTests" />.</summary>
[Trait("Category", "Integration")]
public sealed class CommitHistoryTests(CommitHistoryWorld world) : IClassFixture<CommitHistoryWorld>
{
    private static readonly DateTimeOffset Since = new(2026, 9, 10, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private GitProcess Need()
    {
        if (world.Git is null)
            Assert.Skip("git is not installed here");
        return world.Git;
    }

    private static string Show(RepositoryCommits c)
    {
        return string.Join(" | ", c.Files.Select(f =>
            $"{f.Path}: {string.Join(',', f.Days.Select(d => d.ToString("MM-dd", CultureInfo.InvariantCulture)))} last {f.LastCommitAt:MM-dd HH:mm}"));
    }

    // git's own window, rename detection, name quoting and tree: a rename counts for its new name, and neither a deleted
    // file nor a submodule's link is listed
    [Fact]
    public async Task CommitDays_FilesOfTheHeadTree_TheirDaysInTheWindow()
    {
        var commits = await new SourceHistory(Need()).CommitDaysAsync(world.Repo, Since, [world.Repo], Ct);

        Assert.Null(commits.Problem);
        Assert.Equal((false, false, 0), (commits.Cut, commits.TreeCut, commits.Unreadable));
        Assert.Equal(
            "docs/Über uns.md: 10-01 last 10-01 10:00 | src/a.cs: 10-01,10-02 last 10-03 02:30 | src/b.cs: 10-02 last 10-03 02:30"
            + " | src/new-name.cs: 10-04 last 10-04 10:00", Show(commits));
    }

    // git exits 1 without a word for a repository with no commit, and with the hash for one that has a head
    [Fact]
    public async Task Status_HeadOfEachRepository_OneWithNoCommitYet()
    {
        IGitStatus status = new SourceHistory(Need());

        var report = await status.ReadAsync([world.Repo, world.Unborn], Ct);

        Assert.Null(report.Problem);
        Assert.Equal([(world.Repo, world.Head, false), (world.Unborn, (string?)null, true)],
            report.Repositories.Select(r => (r.Repository, r.Head, r.NoCommitYet)));
        Assert.All(report.Repositories, r => Assert.Null(r.Problem));
    }
}
