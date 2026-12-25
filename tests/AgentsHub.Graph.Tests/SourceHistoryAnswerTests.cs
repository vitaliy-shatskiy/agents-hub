using System.Text.Json;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>What the hub makes of git's answers about a cited file, on recorded answers: the commits, the ranked hunks, the caps, the failures. No git runs.</summary>
public sealed class SourceHistoryAnswerTests : IDisposable
{
    private const string EmptyTreeSha1 = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    private const string EmptyTreeSha256 = "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321";

    private static readonly DateTimeOffset T0 = RecordedChange.T0;

    private readonly RecordedGit _git;
    private readonly string _repo;
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-answers-").FullName;

    public SourceHistoryAnswerTests()
    {
        _repo = GitSkeleton.Make(Path.Combine(_root, "repo"));
        Directory.CreateDirectory(Path.Combine(_repo, "src"));
        File.WriteAllText(Cited, RecordedChange.WorkingText);
        _git = RecordedChange.Git(Path.Combine(_root, "scratch"));
    }

    private string Cited => Path.Combine(_repo, "src", "f.cs");

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private Task<SourceChange> AskAsync(IReadOnlyList<string>? terms = null)
    {
        return new SourceHistory(_git).ChangesSinceAsync(Cited, RecordedChange.Since, [_repo], terms ?? [],
            TestContext.Current.CancellationToken);
    }

    /// <summary>A diff of one file: each hunk its changed lines, no context.</summary>
    private static RecordedAnswer Diff(params int[] addedLines)
    {
        return new RecordedAnswer("diff --git a/f b/f\n--- a/f\n+++ b/f\n" + string.Concat(addedLines.Select((n, h) =>
            $"@@ -{h * 1000},0 +{h * 1000},{n} @@\n" + RecordedChange.Lines(n, i => $"+added {h} {i}"))));
    }

    [Fact]
    public async Task ChangesSince_Answers_TheCommitTheHunksRankedByTheTerms_TheWorkingChangeApart()
    {
        var terms = FactTerms.From("Memory:RescanMinutes sets the period of the rescan", null, null);

        var change = await AskAsync(terms);

        Assert.Null(change.Problem);
        Assert.Equal((_repo, Cited, 1), (change.Repository, change.Path, change.CommitsTotal));
        var commit = Assert.Single(change.Commits);
        Assert.Equal((RecordedChange.SecondHash, "B", "t", T0.AddHours(2)),
            (commit.Hash, commit.Subject, commit.Author, commit.At));
        Assert.Equal(["RescanMinutes"], change.Terms);
        Assert.Equal([(1, false), (0, true)], change.Hunks.Select(h => (h.Position, h.Collapsed)));
        Assert.Contains("-int RescanMinutes = 5;\n+int RescanMinutes = 10;", change.Hunks[0].Text, StringComparison.Ordinal);
        Assert.Contains("-line 5\n+line five changed", change.Hunks[1].Text, StringComparison.Ordinal);
        var uncommitted = Assert.Single(change.Uncommitted);
        Assert.Contains("-line 20\n+changed in the tree", uncommitted.Text, StringComparison.Ordinal);
        Assert.Equal((6, 3, false), (change.DiffLines, change.HunksTotal, change.DiffCut));
    }

    [Fact]
    public async Task ChangesSince_WorkingFileAsInHead_NothingUncommitted_NoSecondDiff()
    {
        await File.WriteAllTextAsync(Cited, RecordedChange.SecondText, TestContext.Current.CancellationToken);

        var change = await AskAsync();

        Assert.Null(change.Problem);
        Assert.Empty(change.Uncommitted);
        Assert.DoesNotContain(_git.Asked, a => a.Contains("--no-index", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChangesSince_FileNotInHead_TheWholeFileIsUncommitted()
    {
        _git.Answers["cat-file"] = RecordedChange.NotInHead(RecordedChange.Path);
        _git.Answers["diff --no-index"] = Diff(40);

        var change = await AskAsync();

        Assert.Null(change.Problem);
        Assert.Equal(40, Assert.Single(change.Uncommitted).Lines);
    }

    [Fact]
    public async Task ChangesSince_MoreCommitsThanTheCap_TheNewest20_TotalCounted()
    {
        _git.Answers["log"] = new RecordedAnswer(string.Concat(Enumerable.Range(0, 25).Reverse()
            .Select(i => RecordedChange.LogLine(RecordedChange.SecondHash, T0.AddHours(2).AddMinutes(i), $"c{i}"))));

        var change = await AskAsync();

        Assert.Null(change.Problem);
        Assert.Equal((20, 25), (change.Commits.Count, change.CommitsTotal));
        Assert.Equal(("c24", "c5"), (change.Commits[0].Subject, change.Commits[^1].Subject));
    }

    // the cap itself is DiffRankingTests'; here: one cap over both diffs, the committed one first
    [Theory]
    [InlineData(250, 100, 250, 50)]
    [InlineData(400, 100, 300, 0)]
    [InlineData(100, 100, 100, 100)]
    public async Task ChangesSince_BothDiffs_ShareOneCapOf300_TotalsBeforeTheCut(int committed, int uncommitted,
        int committedShown, int uncommittedShown)
    {
        _git.Answers["diff"] = Diff(committed);
        _git.Answers["diff --no-index"] = Diff(uncommitted) with { Code = 1 };

        var change = await AskAsync();

        Assert.Null(change.Problem);
        Assert.Equal((committedShown, uncommittedShown),
            (change.Hunks.Sum(h => h.Lines), change.Uncommitted.Sum(h => h.Lines)));
        Assert.Equal((committed + uncommitted, 2, committed + uncommitted > 300),
            (change.DiffLines, change.HunksTotal, change.DiffCut));
    }

    [Fact]
    public async Task ChangesSince_DiffOver5000Lines_ReadStops_LinesCutAt500Characters()
    {
        _git.Answers["diff"] = new RecordedAnswer("diff --git a/f b/f\n--- a/f\n+++ b/f\n@@ -0,0 +1,6001 @@\n+"
                                                  + new string('x', 2000) + "\n"
                                                  + RecordedChange.Lines(6000, i => $"+line {i}"));

        var change = await AskAsync();

        Assert.Null(change.Problem);
        Assert.True(change.DiffCut);
        Assert.Equal(5000 - 4 + 2, change.DiffLines); // 5000 lines read, 4 of them headers; and the working change's 2
        Assert.Equal("+" + new string('x', 499), change.Hunks[0].Text.Split('\n')[0]);
    }

    [Theory]
    [InlineData(true, 40, "", EmptyTreeSha1)] // the listed commit's hash tells the object format
    [InlineData(true, 64, "", EmptyTreeSha256)]
    [InlineData(false, 0, RecordedChange.Sha1Format, EmptyTreeSha1)] // no commit listed: git is asked
    [InlineData(false, 0, RecordedChange.Sha256Format, EmptyTreeSha256)]
    public async Task ChangesSince_NoCommitBeforeSince_DiffedAgainstTheEmptyTree(bool listed, int hashLength,
        string format, string tree)
    {
        _git.Answers["rev-list"] = new RecordedAnswer("");
        _git.Answers["log"] =
            new RecordedAnswer(listed ? RecordedChange.LogLine(new string('a', hashLength), T0.AddHours(2), "B") : "");
        _git.Answers["rev-parse"] = new RecordedAnswer(format);

        var change = await AskAsync();

        Assert.Null(change.Problem);
        Assert.Equal(2, change.Hunks.Count);
        Assert.Contains(_git.Asked, a => a.EndsWith($" {tree} HEAD -- src/f.cs", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("log")]
    [InlineData("rev-list")]
    [InlineData("diff")]
    [InlineData("cat-file")]
    [InlineData("diff --no-index")]
    [InlineData("config")]
    public async Task ChangesSince_GitFails_OnlyTheHubsSentence_GitsWordsInTheLog(string command)
    {
        const string Said = "fatal: unexpected line in .git/packed-refs: PLANTED-MARKER-LINE";
        _git.Answers[command] = new RecordedAnswer("", 128, Said);

        var change = await AskAsync();

        Assert.Equal($"git could not read the repository {_repo}", change.Problem);
        Assert.DoesNotContain("PLANTED-MARKER-LINE", JsonSerializer.Serialize(change), StringComparison.Ordinal);
        Assert.Equal([$"exit 128: {Said}"], _git.Logged);
    }

    [Fact]
    public async Task ChangesSince_GitUnusable_ItsProblem_NothingAsked()
    {
        var git = new RecordedGit(_root) { Problem = "no git here" };

        var change = await new SourceHistory(git).ChangesSinceAsync(Cited, T0, [_repo], [],
            TestContext.Current.CancellationToken);

        Assert.Equal("no git here", change.Problem);
        Assert.Empty(git.Asked);
    }

    // a configured working tree elsewhere is never read: in config, and in config.worktree
    [Theory]
    [InlineData("config")]
    [InlineData("config.worktree")]
    public async Task ChangesSince_CoreWorktreeSet_Refused_NothingElseAsked(string name)
    {
        await File.WriteAllTextAsync(Path.Combine(_repo, ".git", name), "[core]\n\tworktree = C:/elsewhere\n",
            TestContext.Current.CancellationToken);
        _git.Answers[name] = new RecordedAnswer("C:/elsewhere\n");

        var change = await AskAsync();

        Assert.Equal(
            $"the repository {_repo} sets core.worktree: the hub reads only a working tree inside the repository",
            change.Problem);
        Assert.Empty(change.Hunks);
        Assert.Empty(change.Uncommitted);
        Assert.All(_git.Asked, a => Assert.EndsWith(" --get core.worktree", a, StringComparison.Ordinal));
        Assert.EndsWith($"--file {Path.Combine(_repo, ".git", name)} --get core.worktree", _git.Asked[^1],
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChangesSince_FileOutsideTheRepositories_Refused_NothingAsked()
    {
        // repo2 shares the repository's name as a prefix; elsewhere is only not in it
        foreach (var folder in new[] { "other", "repo2", "elsewhere" })
            await File.WriteAllTextAsync(
                Path.Combine(Directory.CreateDirectory(Path.Combine(_root, folder)).FullName, "f.md"), "x\n",
                TestContext.Current.CancellationToken);
        var history = new SourceHistory(_git);
        var separator = Path.DirectorySeparatorChar;

        foreach (var path in new[]
                 {
                     Path.Combine(_root, "elsewhere", "f.md"), Path.Combine(_root, "other", "f.md"),
                     $"{_repo}{separator}..{separator}other{separator}f.md", Path.Combine(_root, "repo2", "f.md"),
                     "f.md", _repo, _repo + separator
                 })
        {
            var change = await history.ChangesSinceAsync(path, T0, [_repo], [], TestContext.Current.CancellationToken);
            Assert.Equal($"not in a repository the hub knows: {path}", change.Problem);
        }

        Assert.StartsWith("not in a repository the hub knows:",
            (await history.ChangesSinceAsync(Cited, T0, [], [], TestContext.Current.CancellationToken)).Problem,
            StringComparison.Ordinal);
        Assert.Empty(_git.Asked);
    }

    /// <summary>On Windows the case of the path does not matter.</summary>
    [Fact]
    public async Task ChangesSince_PathInAnotherCase_FoundOnWindows()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("paths differ by case here");

        var change = await new SourceHistory(_git).ChangesSinceAsync(Path.Combine(_repo.ToUpperInvariant(), "src", "f.cs"),
            RecordedChange.Since, [_repo], [], TestContext.Current.CancellationToken);

        Assert.Null(change.Problem);
        Assert.Single(change.Commits);
    }

    [Fact]
    public async Task ChangesSince_NoGitFolder_AGitFile_AGitFileCited_Refused_NothingAsked()
    {
        var ct = TestContext.Current.CancellationToken;
        var plain = Directory.CreateDirectory(Path.Combine(_root, "plain")).FullName;
        var redirected = Directory.CreateDirectory(Path.Combine(_root, "redirected")).FullName;
        await File.WriteAllTextAsync(Path.Combine(redirected, ".git"),
            $"gitdir: {Path.Combine(_repo, ".git").Replace('\\', '/')}\n", ct);
        var history = new SourceHistory(_git);

        var none = await history.ChangesSinceAsync(Path.Combine(plain, "f.md"), T0, [plain], [], ct);
        var file = await history.ChangesSinceAsync(Path.Combine(redirected, "f.md"), T0, [redirected], [], ct);
        var config = await history.ChangesSinceAsync(Path.Combine(_repo, ".git", "config"), T0, [_repo], [], ct);

        Assert.Equal(
            $"the repository {plain} has no .git: the hub reads only a repository with a .git directory of its own",
            none.Problem);
        Assert.StartsWith($"the repository {redirected} has a .git file (a gitdir redirect)", file.Problem,
            StringComparison.Ordinal);
        Assert.StartsWith("not a working file the hub reads", config.Problem, StringComparison.Ordinal);
        Assert.Empty(_git.Asked);
    }

    [Fact]
    public async Task ChangesSince_ConfigIncludesAnotherFile_Refused_NothingAsked()
    {
        foreach (var header in new[] { "[include]", "[includeIf \"gitdir/i:C:/x/\"]", "[core][INCLUDE]" })
        {
            await File.WriteAllTextAsync(Path.Combine(_repo, ".git", "config"), $"{header}\n\tpath = C:/other.cfg\n",
                TestContext.Current.CancellationToken);

            var change = await AskAsync();

            Assert.StartsWith($"the repository {_repo} includes another config file", change.Problem,
                StringComparison.Ordinal);
        }

        Assert.Empty(_git.Asked);
    }

    /// <summary>A .git that appears between the check and the open is never used.</summary>
    [Fact]
    public async Task ChangesSince_GitFolderMadeAfterTheCheck_NeverUsed()
    {
        var plain = Directory.CreateDirectory(Path.Combine(_root, "plain")).FullName;
        await File.WriteAllTextAsync(Path.Combine(plain, "f.md"), "f\n", TestContext.Current.CancellationToken);
        var history = new SourceHistory(_git)
        {
            BeforeOpen = () =>
            {
                GitSkeleton.Make(plain);
                return Task.CompletedTask;
            }
        };

        var change = await history.ChangesSinceAsync(Path.Combine(plain, "f.md"), T0, [plain], [],
            TestContext.Current.CancellationToken);

        Assert.Contains("no .git", change.Problem, StringComparison.Ordinal);
        Assert.Empty(_git.Asked);
    }

    /// <summary>The copies are the two sides of the diff, alone in a folder of their own that is gone after the call.</summary>
    [Fact]
    public async Task ChangesSince_WorkingChange_DiffsTwoCopiesInAScratchFolder_RemovedAfter()
    {
        IReadOnlyList<(string Name, string Text)> copies = [];
        var history = new SourceHistory(_git)
        {
            BeforeDiff = scratch =>
            {
                copies =
                [
                    .. Directory.EnumerateFileSystemEntries(scratch).Order(StringComparer.Ordinal)
                        .Select(f => (Path.GetFileName(f), File.ReadAllText(f)))
                ];
                return Task.CompletedTask;
            }
        };

        var change = await history.ChangesSinceAsync(Cited, RecordedChange.Since, [_repo], [],
            TestContext.Current.CancellationToken);

        Assert.Null(change.Problem);
        Assert.Equal([("a", RecordedChange.SecondText), ("b", RecordedChange.WorkingText)], copies);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_root, "scratch")));
    }
}
