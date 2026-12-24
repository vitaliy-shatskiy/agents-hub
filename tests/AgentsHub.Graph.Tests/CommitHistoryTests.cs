using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     The commit listing of the hub's git reader over temp repositories; skipped without git. Nested classes run in
///     parallel.
/// </summary>
public abstract class CommitHistoryTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Since = new(2026, 9, 10, 0, 0, 0, TimeSpan.Zero);
    private static readonly string? GitPath = GitOnPath.Value;

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-commits-").FullName;

    private static CancellationToken None => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
            TempDirs.DeleteTree(_root);
    }

    private SourceHistory Make(int treeLines = CommitHistoryLimits.MaxLines)
    {
        if (GitPath is null)
            Assert.Skip("git is not installed here");
        return new SourceHistory(GitTestContainer.Process(GitPath, Path.Combine(_root, "hub-data", "git-scratch")))
        { TreeLines = treeLines };
    }

    private string NewRepo(string name = "repo")
    {
        var repo = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        EmptyGitRepo.CopyInto(repo); // as git init -q, without a git start
        GitTestContainer.Grant(repo);
        return repo;
    }

    /// <summary>One commit of <paramref name="files" />: one <c>git add</c> for all of them, one <c>git commit</c>.</summary>
    private static void Commit(string repo, DateTimeOffset at, string message,
        params (string Path, string Text)[] files)
    {
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(repo, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }

        if (files.Length > 0)
            Git(repo, null, ["add", "--", .. files.Select(f => f.Path)]);
        Git(repo, at, "-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false", "commit", "-q", "-m",
            message);
    }

    /// <summary>git isolated as <see cref="TestGit" /> starts it.</summary>
    private static void Git(string dir, DateTimeOffset? at, params string[] args)
    {
        TestGit.Checked(GitPath!, dir, args, at);
    }

    private static string Show(RepositoryCommits c)
    {
        return string.Join(" | ", c.Files.Select(f =>
            $"{f.Path}: {string.Join(',', f.Days.Select(d => d.ToString("MM-dd", CultureInfo.InvariantCulture)))} last {f.LastCommitAt:MM-dd HH:mm}"));
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part1 : CommitHistoryTests
    {
        [Fact]
        public async Task Commits_Last30Days_PerFile()
        {
            var history = Make();
            var repo = NewRepo();
            Commit(repo, new DateTimeOffset(2026, 8, 1, 9, 0, 0, TimeSpan.Zero), "before the window",
                ("old.md", "old\n"), ("src/a.cs", "0\n"));
            Commit(repo, T0, "A", ("src/a.cs", "1\n"), ("docs/Über uns.md", "x\n"));
            Commit(repo, T0.AddHours(3), "B the same day", ("src/a.cs", "2\n"));
            // a commit near midnight in its own offset: its day is the one its author saw (02.10), its instant 03.10 02:30 UTC
            Commit(repo, new DateTimeOffset(2026, 10, 2, 23, 30, 0, TimeSpan.FromHours(-3)), "C", ("src/a.cs", "3\n"),
                ("src/b.cs", "b\n"));

            var commits = await history.CommitDaysAsync(repo, Since, [repo], None);

            Assert.Null(commits.Problem);
            Assert.Equal((false, 0), (commits.Cut, commits.Unreadable));
            Assert.Equal(
                "docs/Über uns.md: 10-01 last 10-01 10:00 | src/a.cs: 10-01,10-02 last 10-03 02:30 | src/b.cs: 10-02 last 10-03 02:30",
                Show(commits));
        }

        /// <summary>A commit's day is the day of its own offset, never moved to its UTC day.</summary>
        [Fact]
        public async Task Commits_TheDayIsTheCommitsOwn_NotTheUtcDay()
        {
            var history = Make();
            var repo = NewRepo();
            var east = TimeSpan.FromHours(3);
            Commit(repo, new DateTimeOffset(2026, 10, 5, 23, 30, 0, east), "late evening",
                ("f.md", "1\n")); // 05.10 20:30 UTC
            Commit(repo, new DateTimeOffset(2026, 10, 7, 0, 30, 0, east), "after midnight",
                ("f.md", "2\n")); // 06.10 21:30 UTC

            var commits = await history.CommitDaysAsync(repo, Since, [repo], None);

            Assert.Equal("f.md: 10-05,10-07 last 10-06 21:30", Show(commits));
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part2 : CommitHistoryTests
    {
        [Fact]
        public async Task Commits_Rename_CountsTheNewPath()
        {
            var history = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A",
                ("src/old-name.cs", string.Concat(Enumerable.Range(1, 20).Select(i => $"line {i}\n"))));
            Git(repo, null, "mv", "src/old-name.cs", "src/new-name.cs");
            Commit(repo, T0.AddDays(2), "rename");

            var commits = await history.CommitDaysAsync(repo, Since, [repo], None);

            // the commit that renames counts for the new name; the name it had is no file of the tree any more and gets no row
            Assert.Equal("src/new-name.cs: 10-03 last 10-03 10:00", Show(commits));
        }

        /// <summary>
        ///     Only a file of HEAD's tree is listed: a row for anything else would make a file node of a path that is no file - a
        ///     deleted file, or a submodule's gitlink (a commit, not a file).
        /// </summary>
        [Fact]
        public async Task Commits_OnlyFilesOfTheHeadTree_NoDeletedFile_NoSubmoduleLink()
        {
            var history = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("src/a.cs", "1\n"), ("src/gone.cs", "g\n"));
            Git(repo, null, "rm", "-q", "src/gone.cs");
            Git(repo, null, "update-index", "--add", "--cacheinfo", $"160000,{new string('1', 40)},vendor/lib");
            Commit(repo, T0.AddDays(1), "B: a file deleted, a submodule link added");

            var commits = await history.CommitDaysAsync(repo, Since, [repo], None);

            Assert.Null(commits.Problem);
            Assert.Equal("src/a.cs: 10-01 last 10-01 10:00", Show(commits));
        }

        /// <summary>A cut tree listing is reported and drops no committed file; a whole one is not said to be cut.</summary>
        [Fact]
        public async Task Commits_TheTreeListingPassesItsCap_SaysTreeCut_DropsNoFile()
        {
            var capped = Make(2);
            var repo = NewRepo();
            Commit(repo, T0, "A", ("src/a.cs", "1\n"), ("src/b.cs", "2\n"), ("src/c.cs", "3\n"));

            var cut = await capped.CommitDaysAsync(repo, Since, [repo], None);
            var whole = await Make().CommitDaysAsync(repo, Since, [repo], None);

            Assert.Equal(((string?)null, true, false, 3), (cut.Problem, cut.TreeCut, cut.Cut, cut.Files.Count));
            Assert.Equal(((string?)null, false, false, 3),
                (whole.Problem, whole.TreeCut, whole.Cut, whole.Files.Count));
        }

        [Fact]
        public async Task Commits_ARepositoryNotConfigured_Refused_NoGitStarted()
        {
            if (GitPath is null)
                Assert.Skip("git is not installed here");
            var git = GitTestContainer.Process(GitPath, Path.Combine(_root, "hub-data", "git-scratch"));
            var history = new SourceHistory(git);
            var (known, other) = (NewRepo("known"), NewRepo("other"));
            Commit(other, T0, "A", ("a.md", "a\n"));

            var commits = await history.CommitDaysAsync(other, Since, [known], None);
            var inside = await history.CommitDaysAsync(Path.Combine(known, "sub"), Since, [known], None);

            Assert.Equal($"not a repository the hub knows: {other}", commits.Problem);
            Assert.StartsWith("not a repository the hub knows", inside.Problem, StringComparison.Ordinal);
            Assert.Empty(commits.Files);
            Assert.Equal(0, git.Starts);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    public sealed class NoGit : CommitHistoryTests
    {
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
        public async Task Commits_GitMissing_ProblemNoFiles()
        {
            var repo = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
            var history = new SourceHistory(new GitOptions(Path.Combine(_root, "no-such-git.exe"),
                Path.Combine(_root, "hub-data", "git-scratch")));

            var commits = await history.CommitDaysAsync(repo, Since, [repo], None);

            Assert.NotNull(commits.Problem);
            Assert.Empty(commits.Files);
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
    }
}
