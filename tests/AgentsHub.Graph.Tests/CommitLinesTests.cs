using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>What the hub makes of git's commit listing: days, files of the tree, caps, refusals. No git runs.</summary>
public sealed class CommitLinesTests : IDisposable
{
    private static readonly DateTimeOffset T0 = CommitHistoryWorld.T0;
    private static readonly DateTimeOffset Since = new(2026, 9, 10, 0, 0, 0, TimeSpan.Zero);

    private readonly RecordedGit _git;
    private readonly string _repo;
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-commit-lines-").FullName;

    public CommitLinesTests()
    {
        _repo = GitSkeleton.Make(Path.Combine(_root, "repo"));
        _git = new RecordedGit(_root)
        {
            Answers =
            {
                ["log"] = new RecordedAnswer(
                    "\u001e2026-10-01T10:00:00Z\n\nM\tsrc/a.cs\nA\tsrc/b.cs\nA\tsrc/c.cs\n"),
                ["ls-tree"] = new RecordedAnswer(string.Concat(
                    "abc".Select(f => $"100644 blob {new string('1', 40)}\tsrc/{f}.cs\n")))
            }
        };
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    /// <summary>A cut tree listing is reported and drops no committed file; a whole one is not said to be cut.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task CommitDays_TreeListingAtItsCap_SaysTreeCut_DropsNoFile(int cap, bool cut)
    {
        var commits = await new SourceHistory(_git) { TreeLines = cap }.CommitDaysAsync(_repo, Since, [_repo], Ct);

        Assert.Equal(((string?)null, cut, false), (commits.Problem, commits.TreeCut, commits.Cut));
        Assert.Equal(["src/a.cs", "src/b.cs", "src/c.cs"], commits.Files.Select(f => f.Path), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("log")]
    [InlineData("ls-tree")]
    [InlineData("config")]
    public async Task CommitDays_GitFails_OnlyTheHubsSentence_NoFiles(string command)
    {
        _git.Answers[command] = new RecordedAnswer("", 128, "fatal: PLANTED");

        var commits = await new SourceHistory(_git).CommitDaysAsync(_repo, Since, [_repo], Ct);

        Assert.Equal($"git could not read the repository {_repo}", commits.Problem);
        Assert.Empty(commits.Files);
    }

    [Fact]
    public async Task CommitDays_RepositoryNotConfigured_Refused_NothingAsked()
    {
        var other = GitSkeleton.Make(Path.Combine(_root, "other"));
        var history = new SourceHistory(_git);

        var commits = await history.CommitDaysAsync(other, Since, [_repo], Ct);
        var inside = await history.CommitDaysAsync(Path.Combine(_repo, "sub"), Since, [_repo], Ct);

        Assert.Equal($"not a repository the hub knows: {other}", commits.Problem);
        Assert.StartsWith("not a repository the hub knows", inside.Problem, StringComparison.Ordinal);
        Assert.Empty(commits.Files);
        Assert.Empty(_git.Asked);
    }

    [Fact]
    public async Task CommitDays_GitMissing_ProblemNoFiles()
    {
        var history = new SourceHistory(new GitOptions(Path.Combine(_root, "no-such-git.exe"),
            Path.Combine(_root, "hub-data", "git-scratch")));

        var commits = await history.CommitDaysAsync(_repo, Since, [_repo], Ct);

        Assert.NotNull(commits.Problem);
        Assert.Empty(commits.Files);
    }

    /// <summary>A tree listing stopped at the line cap drops no committed file.</summary>
    [Fact]
    public void OfTree_AListingCutAtTheCap_DropsNoFile()
    {
        FileCommits[] files =
        [
            new("src/a.cs", T0, [DateOnly.FromDateTime(T0.UtcDateTime)]),
            new("src/z.cs", T0, [DateOnly.FromDateTime(T0.UtcDateTime)])
        ];
        string[] tree = ["100644 blob 1111111111111111111111111111111111111111\tsrc/a.cs"];

        Assert.Equal(["src/a.cs"], SourceHistory.OfTree(files, tree, false).Select(f => f.Path), StringComparer.Ordinal);
        Assert.Equal(["src/a.cs", "src/z.cs"], SourceHistory.OfTree(files, tree, true).Select(f => f.Path), StringComparer.Ordinal);
    }

    [Fact]
    public void TreeFiles_BlobsOnly()
    {
        var files = SourceHistory.TreeFiles(
        [
            "100644 blob 1111111111111111111111111111111111111111\tsrc/a.cs",
            "100755 blob 2222222222222222222222222222222222222222\ttools/run.sh",
            "160000 commit 3333333333333333333333333333333333333333\tvendor/lib",
            "120000 blob 4444444444444444444444444444444444444444\tlink", "", "no tab"
        ]);

        Assert.Equal(["src/a.cs", "tools/run.sh"], files.Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    [Fact]
    public void CommitFiles_WhatGitSaysIsChecked_AQuotedPathACommitBeforeTheWindowALineThatIsNoStatus()
    {
        var (files, unreadable) = SourceHistory.CommitFiles(
        [
            "\u001e2026-10-01T10:00:00+00:00", "", "M\tsrc/a.cs", "R100\tsrc/x.cs\tsrc/y.cs",
            "A\t\"src/tab\\there.cs\"", "A\t../outside.cs", "not a status line", "m\tlower.cs",
            "\u001e2026-08-01T10:00:00+00:00", "M\tsrc/a.cs", "\u001enot a date", "M\tsrc/never.cs"
        ], Since);

        Assert.Equal(["src/a.cs", "src/y.cs"], files.Select(f => f.Path), StringComparer.Ordinal);
        Assert.Equal(2, unreadable);
        Assert.All(files, f => Assert.Equal([new DateOnly(2026, 10, 1)], f.Days));
    }

    /// <summary>A commit's day is the day of its own offset, never moved to its UTC day.</summary>
    [Fact]
    public void CommitFiles_CommitsNearMidnight_TheDaysAreTheirOwn_TheLastIsInUtc()
    {
        var (files, _) = SourceHistory.CommitFiles(
        [
            "\u001e2026-10-07T00:30:00+03:00", "", "M\tf.md", // 06.10 21:30 UTC
            "\u001e2026-10-05T23:30:00+03:00", "", "M\tf.md" // 05.10 20:30 UTC
        ], Since);

        var file = Assert.Single(files);
        Assert.Equal([new DateOnly(2026, 10, 5), new DateOnly(2026, 10, 7)], file.Days);
        Assert.Equal(new DateTimeOffset(2026, 10, 6, 21, 30, 0, TimeSpan.Zero), file.LastCommitAt);
        Assert.Equal(TimeSpan.Zero, file.LastCommitAt.Offset);
    }
}
