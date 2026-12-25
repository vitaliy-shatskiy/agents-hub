using System.Text.RegularExpressions;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>
/// What only the real git shows about a cited file: the meaning of the arguments the hub gives it, and what it does not
/// run or read. What the hub makes of its answers is checked in <see cref="SourceHistoryAnswerTests" />.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SourceHistoryGitTests(SourceHistoryGitWorld world) : IClassFixture<SourceHistoryGitWorld>
{
    private static readonly DateTimeOffset T0 = SourceHistoryGitWorld.T0;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GitProcess Need(SourceHistoryGitWorld world)
    {
        if (world.Git is null)
            Assert.Skip("git is not installed here");
        return world.Git;
    }

    private Task<SourceChange> ChangesAsync(string file, DateTimeOffset since)
    {
        return new SourceHistory(Need(world)).ChangesSinceAsync(SourceHistoryGitWorld.File(world.Repo, file), since,
            [world.Repo], [], Ct);
    }

    // the recordings the unit tests replay are what this git answers
    [Fact]
    public async Task Recordings_AreWhatGitAnswers()
    {
        var git = new ListeningGit(Need(world));

        var change = await new SourceHistory(git).ChangesSinceAsync(
            SourceHistoryGitWorld.File(world.Repo, RecordedChange.Path), RecordedChange.Since, [world.Repo], [], Ct);

        Assert.Null(change.Problem);
        var recorded = RecordedChange.Git("").Answers;
        Assert.Equal(["config", "log", "rev-list", "diff", "cat-file", "diff --no-index"], git.Heard.Keys,
            StringComparer.Ordinal);
        Assert.All(git.Heard.Where(h => h.Key is not "diff --no-index"),
            h => Assert.Equal((recorded[h.Key].Code, recorded[h.Key].Output), (h.Value.Code, h.Value.Output)));
        // the header of the copies' diff names the scratch folder
        static string Hunks(string diff)
        {
            return diff[diff.IndexOf("@@", StringComparison.Ordinal)..];
        }

        Assert.Equal(1, git.Heard["diff --no-index"].Code);
        Assert.Equal(Hunks(RecordedChange.WorkingDiff), Hunks(git.Heard["diff --no-index"].Output));
    }

    // the same for a file no commit holds, asked from before the first commit: git's words and its object format
    [Fact]
    public async Task Recordings_FileNotInHead_NothingBeforeSince_AreWhatGitAnswers()
    {
        var git = new ListeningGit(Need(world));

        var change = await new SourceHistory(git).ChangesSinceAsync(
            SourceHistoryGitWorld.File(world.Repo, SourceHistoryGitWorld.Untracked), T0.AddHours(-1), [world.Repo], [],
            Ct);

        Assert.Null(change.Problem);
        Assert.Empty(change.Commits);
        Assert.Empty(change.Hunks);
        Assert.Equal("+one\n+two", Assert.Single(change.Uncommitted).Text);
        Assert.Equal(new RecordedAnswer(""), git.Heard["rev-list"]);
        Assert.Equal(new RecordedAnswer(RecordedChange.Sha1Format), git.Heard["rev-parse"]);
        Assert.Equal(RecordedChange.NotInHead(SourceHistoryGitWorld.Untracked), git.Heard["cat-file"]);
    }

    // git's own words for the other object format, and for a working tree named in config.worktree alone
    [Fact]
    public async Task Recordings_Sha256Format_WorktreeElsewhere_AreWhatGitAnswers()
    {
        var git = new ListeningGit(Need(world));
        var repo = Directory.CreateTempSubdirectory("aghub-sha256-").FullName;
        try
        {
            TestGit.Checked(GitOnPath.Value!, repo, ["init", "-q", "--object-format=sha256"]);
            GitTestContainer.Grant(repo);
            await git.RunLinesAsync(repo, ["rev-parse", "--show-object-format"], 10, 500, Ct);
            await File.WriteAllTextAsync(Path.Combine(repo, ".git", "config.worktree"),
                "[core]\n\tworktree = C:/elsewhere\n", Ct);

            var change = await new SourceHistory(git).ChangesSinceAsync(Path.Combine(repo, "f.md"), T0, [repo], [], Ct);

            Assert.Equal(new RecordedAnswer(RecordedChange.Sha256Format), git.Heard["rev-parse"]);
            Assert.Contains("sets core.worktree", change.Problem, StringComparison.Ordinal);
            Assert.Equal((1, new RecordedAnswer("C:/elsewhere\n")),
                (git.Heard["config"].Code, git.Heard["config.worktree"]));
        }
        finally
        {
            TempDirs.DeleteTree(repo);
        }
    }

    // git's --since, --before and the empty tree: the window's edges, and names git could take for options or patterns
    [Theory]
    [InlineData("second.md", 60, "S", "-old\n+new")] // a commit in since's own second is listed and diffed
    [InlineData("-x.md", 60, "B", "+dash")] // a name that starts like an option
    [InlineData("[ab].md", 60, "", "")] // as a pattern it would match a.md, which B changed
    [InlineData("added.md", 60, "B", "+one\n+two\n+three")]
    [InlineData("g.md", -60, "C,A", "+g two")] // nothing before since: against the empty tree
    [InlineData("attr.md", 60, "B", "-old\n+new")] // the working tree's .gitattributes calls it binary
    public async Task ChangesSince_FileOfTheHistory_ItsCommitsAndDiff(string file, int minutes, string commits,
        string diff)
    {
        var change = await ChangesAsync(file, T0.AddMinutes(minutes).AddMilliseconds(400));

        Assert.Null(change.Problem);
        Assert.Equal(commits, string.Join(',', change.Commits.Select(c => c.Subject)));
        Assert.Equal(diff, string.Join('\n', change.Hunks.Select(h => h.Text)));
        Assert.Empty(change.Uncommitted);
    }

    // git lists no commit of a branch merged later with older dates, and its diff still shows the change
    [Fact]
    public async Task ChangesSince_MergedBranchWithOlderCommits_NoCommitTheDiffShown()
    {
        var change = await new SourceHistory(Need(world)).ChangesSinceAsync(
            SourceHistoryGitWorld.File(world.Merged, "f.md"), T0.AddHours(2), [world.Merged], [], Ct);

        Assert.Null(change.Problem);
        Assert.Empty(change.Commits);
        Assert.Equal("-one\n+two", Assert.Single(change.Hunks).Text);
    }

    // git itself runs a repository's clean filter, and calls attr.md binary, when it reads the working tree
    [Fact]
    public async Task ChangesSince_RepositoryFilter_NeverRuns_UncommittedStillShown()
    {
        Need(world);
        Assert.Contains("Binary files", world.Plain("diff", "HEAD~3", "HEAD", "--", "attr.md"), StringComparison.Ordinal);
        world.Plain("diff", "HEAD", "--", "filter.md");
        Assert.True(File.Exists(world.FilterRan), "the control filter did not run: the test proves nothing");
        File.Delete(world.FilterRan);

        var change = await ChangesAsync("filter.md", T0.AddHours(1));

        Assert.Null(change.Problem);
        Assert.False(File.Exists(world.FilterRan));
        Assert.Equal(" line1\n+line2", Assert.Single(change.Uncommitted).Text);
    }

    // git applies a filter of a repository planted in its folder; the hub's diff of two copies does not look for one
    [Fact]
    public async Task ChangesSince_RepositoryPlantedInTheScratchFolder_NeverApplies()
    {
        var marker = Path.Combine(Path.GetTempPath(), $"aghub-planted-{Guid.NewGuid():N}.txt");
        string? scratch = null;
        var history = new SourceHistory(Need(world))
        {
            BeforeDiff = async s =>
            {
                scratch = s;
                EmptyGitRepo.CopyInto(s);
                await File.AppendAllTextAsync(Path.Combine(s, ".git", "config"),
                    $"[filter \"planted\"]\n\tclean = \"echo ran >> '{marker.Replace('\\', '/')}'; cat\"\n", Ct);
                await File.WriteAllTextAsync(Path.Combine(s, ".gitattributes"), "* filter=planted\n", Ct);
                Assert.Equal(1, TestGit.Run(GitOnPath.Value!, s, ["diff", "--no-index", "--", "a", "b"]).Code);
                Assert.True(File.Exists(marker), "the control filter did not run: the test proves nothing");
                File.Delete(marker);
            }
        };

        var change = await history.ChangesSinceAsync(SourceHistoryGitWorld.File(world.Repo, RecordedChange.Path),
            RecordedChange.Since, [world.Repo], [], Ct);

        Assert.Null(change.Problem);
        Assert.False(File.Exists(marker), "the planted repository's filter ran");
        Assert.Contains("+changed in the tree", Assert.Single(change.Uncommitted).Text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(scratch));
    }

    // git's own reading of its command line and environment: every setting the hub gives it wins over the repository's
    [Fact]
    public async Task RunLines_RepositoryCall_NamesItsGitDirectory_EmptyHooks_NoOuterConfig_NoTransport()
    {
        var git = Need(world);
        var config = await git.RunLinesAsync(world.Repo, ["config", "--list", "--show-scope"], 1000, 500, Ct);
        var named = await git.RunLinesAsync(world.Repo, ["rev-parse", "--git-dir"], 10, 500, Ct);
        var remote = await git.RunLinesAsync(world.Repo, ["ls-remote", "hubtest::nowhere"], 10, 500, Ct);

        Assert.Equal((0, 0), (config.Code, named.Code));
        Assert.All(SourceHistoryGitWorld.Protocols, // control: the repository allows every one
            p => Assert.Contains($"local\tprotocol.{p}.allow=always", config.Lines, StringComparer.Ordinal));
        Assert.All(config.Lines, l => Assert.Matches("^(local|command)\t", l));
        // the last value of a setting is the one git uses
        var last = config.Lines.Select(l => l[(l.IndexOf('\t', StringComparison.Ordinal) + 1)..].Split('=', 2))
            .GroupBy(p => p[0], StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Last()[1], StringComparer.Ordinal);
        Assert.All(SourceHistoryGitWorld.Protocols.Except(["hubtest"], StringComparer.Ordinal),
            p => Assert.Equal("never", last[$"protocol.{p}.allow"]));
        var hooks = Path.GetFullPath(last["core.hookspath"]);
        Assert.Equal((world.ScratchRoot, false), (Path.GetDirectoryName(hooks), Directory.Exists(hooks)));
        var next = await git.RunLinesAsync(world.Repo, ["config", "--get", "core.hooksPath"], 10, 500, Ct);
        Assert.NotEqual(hooks, Path.GetFullPath(Assert.Single(next.Lines)), StringComparer.Ordinal); // a folder of each call's own
        Assert.Equal(Path.Combine(world.Repo, ".git"), Path.GetFullPath(Assert.Single(named.Lines)));
        Assert.NotEqual(0, remote.Code);
        Assert.Contains("transport 'hubtest' not allowed", remote.Error, StringComparison.Ordinal);
    }

    // git takes a bare repository by itself; the hub's options make it refuse
    [Fact]
    public async Task RunLines_BareRepository_Refused()
    {
        var git = Need(world);
        var bare = Directory.CreateTempSubdirectory("aghub-bare-").FullName;
        try
        {
            TestGit.Checked(GitOnPath.Value!, bare, ["init", "-q", "--bare"]);

            var answer = await git.RunLinesAsync(bare, ["rev-parse", "--git-dir"], 10, 500, Ct);

            Assert.NotEqual(0, answer.Code);
            Assert.Contains("not a git repository", answer.Error, StringComparison.Ordinal);
        }
        finally
        {
            TempDirs.DeleteTree(bare);
        }
    }

    // git quotes the planted text itself; neither the exception nor the states carry it
    [Fact]
    public async Task CommitProbe_GitFileHoldingOtherText_NeverInItsAnswers()
    {
        var git = Need(world);
        const string Marker = "PLANTED-PROBE-MARKER";
        var repo = Directory.CreateTempSubdirectory("aghub-planted-").FullName;
        try
        {
            EmptyGitRepo.CopyInto(repo);
            await File.WriteAllTextAsync(Path.Combine(repo, ".git", "packed-refs"), Marker + "\n", Ct);
            GitTestContainer.Grant(repo);
            Assert.Contains(Marker, TestGit.Run(GitOnPath.Value!, repo, ["rev-parse", "--verify", "no-such"]).Error,
                StringComparison.Ordinal); // control
            var probe = new GitCommitProbe(git);

            var thrown =
                await Assert.ThrowsAnyAsync<InvalidOperationException>(() => probe.RefExistsAsync(repo, "no-such", Ct));
            var states = await probe.StatesAsync(repo, [world.Hashes[0], "not-a-hash"], Ct);

            Assert.DoesNotContain(Marker, thrown.Message, StringComparison.Ordinal);
            Assert.All(states, s => Assert.DoesNotContain(Marker, s.Why ?? "", StringComparison.Ordinal));
        }
        finally
        {
            TempDirs.DeleteTree(repo);
        }
    }

    // a git stopped by its own time limit: the sentence names the repository, not the scratch folder it ran in
    [Fact]
    public async Task ChangesSince_GitOutOfTime_ProblemNamesTheRepository()
    {
        Need(world);
        var hurried = GitTestContainer.Process(GitOnPath.Value, world.ScratchRoot, TimeSpan.Zero);

        var change = await new SourceHistory(hurried).ChangesSinceAsync(
            SourceHistoryGitWorld.File(world.Repo, "g.md"), T0, [world.Repo], [], Ct);

        Assert.Matches($"^git in {Regex.Escape(world.Repo)} took longer than", change.Problem);
    }
}
