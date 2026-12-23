using System.Diagnostics.CodeAnalysis;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>File names, repository filters, worktree settings, junctions and the time a commit falls in.</summary>
public abstract partial class SourceHistoryTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part2 : SourceHistoryTests
    {
        [Fact]
        public async Task Diff_ReadStopsAt5000Lines_LinesCutAt500Characters()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            History(repo,
                (T0, "A", [("g.md", "g\n")]),
                (T0.AddHours(2), "B", [("f.md", new string('x', 2000) + "\n" + Lines(6000, i => $"line {i}"))]));

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.True(change.DiffCut);
            Assert.InRange(change.DiffLines, 4900,
                SourceHistoryLimits.MaxReadLines); // git's header lines are read, never counted
            var first = change.Hunks[0].Text.Split('\n')[0];
            Assert.Equal("+" + new string('x', SourceHistoryLimits.MaxLineChars - 1), first);
        }

        [Fact]
        public async Task OutsideTheRepositories_Problem_NoGitStarted()
        {
            var (history, git) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("f.md", "f\n"));
            var other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
            await File.WriteAllTextAsync(Path.Combine(other, "f.md"), "o\n", TestContext.Current.CancellationToken);
            var sibling =
                Directory.CreateDirectory(Path.Combine(_root, "repo2"))
                    .FullName; // shares the repository's name as a prefix
            await File.WriteAllTextAsync(Path.Combine(sibling, "f.md"), "s\n", TestContext.Current.CancellationToken);
            // a name whose tail past the repository's length is no separator: only the prefix check refuses it
            var elsewhere = Directory.CreateDirectory(Path.Combine(_root, "elsewhere")).FullName;
            await File.WriteAllTextAsync(Path.Combine(elsewhere, "f.md"), "e\n", TestContext.Current.CancellationToken);

            foreach (var path in new[]
                     {
                         Path.Combine(elsewhere, "f.md"), Path.Combine(other, "f.md"),
                         repo + Path.DirectorySeparatorChar + ".." + Path.DirectorySeparatorChar + "other" +
                         Path.DirectorySeparatorChar + "f.md",
                         Path.Combine(sibling, "f.md"), "f.md", repo, repo + Path.DirectorySeparatorChar
                     })
            {
                var change = await history.ChangesSinceAsync(path, T0.AddHours(-1), [repo], [], None);
                Assert.Equal($"not in a repository the hub knows: {path}", change.Problem);
                Assert.Empty(change.Commits);
            }

            var none = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(-1), [], [], None);
            Assert.StartsWith("not in a repository the hub knows:", none.Problem, StringComparison.Ordinal);
            Assert.Equal(0, git.Starts);

            // control: the same file inside the repository starts git and is answered; on Windows the case of the path does not matter
            var inside = OperatingSystem.IsWindows()
                ? Path.Combine(repo.ToUpperInvariant(), "f.md")
                : Path.Combine(repo, "f.md");
            var change2 = await history.ChangesSinceAsync(inside, T0.AddHours(-1), [repo], [], None);
            Assert.Null(change2.Problem);
            Assert.Single(change2.Commits);
            Assert.True(git.Starts > 0);
        }

        [Fact]
        public async Task DashLeadingFileName_IsAPath()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            History(repo,
                (T0, "A", [("g.md", "g\n")]),
                (T0.AddHours(2), "B", [("-x.md", "dash\n")]));

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "-x.md"), T0.AddHours(1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Equal("B", Assert.Single(change.Commits).Subject);
            Assert.Equal("+dash", Assert.Single(change.Hunks).Text);
        }

        [Fact]
        public async Task PatternCharacters_InAFileName_AreLiteral()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            History(repo,
                (T0, "A", [("[ab].md", "literal\n"), ("a.md", "a\n")]),
                (T0.AddHours(2), "B", [("a.md", "a changed\n")]));

            var change =
                await history.ChangesSinceAsync(Path.Combine(repo, "[ab].md"), T0.AddHours(1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Empty(change.Commits); // as a pattern, [ab].md would match a.md
            Assert.Empty(change.Hunks);
        }

        /// <summary>git over the working tree runs the repository's clean filter (the control); the source history never does.</summary>
        [Fact]
        public async Task RepositoryFilter_NeverRuns_UncommittedStillShown()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            var marker = Path.Combine(_root, "filter-ran.txt");
            Commit(repo, T0, "A", ("f.md", "line1\n"), (".gitattributes", "f.md filter=mark\n"));
            Git(repo, null, "config", "filter.mark.clean", $"echo ran >> '{marker.Replace('\\', '/')}'; cat");
            await File.WriteAllTextAsync(Path.Combine(repo, "f.md"), "line1\nline2\n", TestContext.Current.CancellationToken);
            Git(repo, null, "diff", "HEAD", "--", "f.md"); // control: git over the working tree runs the filter
            Assert.True(File.Exists(marker), "the control filter did not run: the test proves nothing");
            File.Delete(marker);

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(-1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.False(File.Exists(marker));
            Assert.Contains("+line2", Assert.Single(change.Uncommitted).Text, StringComparison.Ordinal);
        }

        /// <summary>The same setting in <c>config.worktree</c>.</summary>
        [Fact]
        public async Task CoreWorktreeElsewhere_InConfigWorktree_Problem()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("settings.json", "{}\n"));
            var secrets = Directory.CreateDirectory(Path.Combine(_root, "secrets")).FullName;
            await File.WriteAllTextAsync(Path.Combine(repo, ".git", "config.worktree"),
                $"[core]\n\tworktree = {secrets.Replace('\\', '/')}\n", TestContext.Current.CancellationToken);

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "settings.json"), T0.AddHours(-1), [repo],
                [], None);

            Assert.Contains("core.worktree", change.Problem, StringComparison.Ordinal);
            Assert.Empty(change.Hunks);
        }

        [Fact]
        public async Task CoreWorktreeElsewhere_Problem()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("settings.json", "{}\n"));
            var secrets = Directory.CreateDirectory(Path.Combine(_root, "secrets")).FullName;
            await File.WriteAllTextAsync(Path.Combine(secrets, "settings.json"), "{ \"key\": \"HUB-ONLY-SECRET\" }\n", TestContext.Current.CancellationToken);
            Git(repo, null, "config", "core.worktree", secrets.Replace('\\', '/'));

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "settings.json"), T0.AddHours(-1), [repo],
                [], None);

            Assert.Contains("core.worktree", change.Problem, StringComparison.Ordinal);
            Assert.Empty(change.Hunks);
            Assert.Empty(change.Uncommitted);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part3 : SourceHistoryTests
    {
        [Fact]
        public async Task JunctionToOutside_Problem_NoGitStarted()
        {
            var (history, git) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", (Path.Combine("link", "secret.txt"), "tracked\n"));
            var outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
            await File.WriteAllTextAsync(Path.Combine(outside, "secret.txt"), "OUTSIDE-CONTENT\n", TestContext.Current.CancellationToken);
            TempDirs.DeleteTree(Path.Combine(repo, "link"));
            Link(Path.Combine(repo, "link"), outside);
            Assert.Equal("OUTSIDE-CONTENT\n",
                await File.ReadAllTextAsync(Path.Combine(repo, "link", "secret.txt"), TestContext.Current.CancellationToken)); // control: the link leads outside

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "link", "secret.txt"), T0.AddHours(-1),
                [repo], [], None);

            Assert.StartsWith("not a working file the hub reads", change.Problem, StringComparison.Ordinal);
            Assert.Equal(0, git.Starts);
            // a cited .git file is refused the same way
            var config = await history.ChangesSinceAsync(Path.Combine(repo, ".git", "config"), T0.AddHours(-1), [repo],
                [], None);
            Assert.StartsWith("not a working file the hub reads", config.Problem, StringComparison.Ordinal);
            Assert.Equal(0, git.Starts);
        }

        [Fact]
        public async Task GitFileRedirect_Problem_NoGitStarted()
        {
            var (history, git) = Make();
            var real = NewRepo();
            Commit(real, T0, "A", ("f.md", "f\n"));
            var redirected = Directory.CreateDirectory(Path.Combine(_root, "redirected")).FullName;
            await File.WriteAllTextAsync(Path.Combine(redirected, ".git"),
                "gitdir: " + Path.Combine(real, ".git").Replace('\\', '/') + "\n", TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(redirected, "f.md"), "f\n", TestContext.Current.CancellationToken);

            var change = await history.ChangesSinceAsync(Path.Combine(redirected, "f.md"), T0.AddHours(-1),
                [redirected], [], None);

            Assert.Contains(".git file", change.Problem, StringComparison.Ordinal);
            Assert.Equal(0, git.Starts);
        }

        /// <summary>A commit in Since's own second is listed and its change is in the diff (the base is one second earlier).</summary>
        [Fact]
        public async Task CommitInSincesSecond_ListedAndDiffed()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            History(repo,
                (T0, "A", [("f.md", "old\n")]),
                (T0.AddHours(1), "B", [("f.md", "new\n")]));

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"),
                T0.AddHours(1).AddMilliseconds(400), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Equal("B", Assert.Single(change.Commits).Subject);
            Assert.Equal("-old\n+new", Assert.Single(change.Hunks).Text);
        }

        /// <summary>A branch merged after Since whose commits carry older dates: no commit is listed, the change still shows.</summary>
        [Fact]
        public async Task NoCommitListed_DiffStillShown()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            var a = Commit(repo, T0, "A", ("f.md", "one\n"), ("g.md", "g\n"));
            var main = Git(repo, null, "rev-parse", "--abbrev-ref", "HEAD").Trim();
            Git(repo, null, "checkout", "-q", "-b", "side", a);
            Commit(repo, T0.AddMinutes(30), "S", ("f.md", "two\n"));
            Git(repo, null, "checkout", "-q", main);
            Commit(repo, T0.AddHours(1), "B", ("g.md", "g2\n"));
            Git(repo, T0.AddHours(3), "-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false",
                "merge", "-q", "--no-ff", "-m", "M", "side");

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(2), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Empty(change.Commits);
            Assert.Equal("-one\n+two", Assert.Single(change.Hunks).Text);
        }

        [Fact]
        public async Task OneCapOverBothDiffs_TotalsAddUp()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            var f = Path.Combine(repo, "f.md");
            History(repo,
                (T0, "A", [("f.md", Lines(400, i => $"line {i}"))]),
                (T0.AddHours(2), "B", [("f.md", Lines(400, i => i <= 200 ? $"committed {i}" : $"line {i}"))]));
            await File.WriteAllTextAsync(f,
                Lines(400, i => i switch { <= 200 => $"committed {i}", >= 300 => $"working {i}", _ => $"line {i}" }), TestContext.Current.CancellationToken);

            var change = await history.ChangesSinceAsync(f, T0.AddHours(1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Equal(400 + 202, change.DiffLines); // 200 - and 200 + committed; 101 - and 101 + uncommitted
            Assert.Equal(2, change.HunksTotal);
            Assert.True(change.DiffCut);
            Assert.Equal(SourceHistoryLimits.MaxDiffLines,
                change.Hunks.Sum(h => h.Lines) + change.Uncommitted.Sum(h => h.Lines));
        }

        [Fact]
        public async Task Timeout_Problem_NeverThrows()
        {
            Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("f.md", "f\n"));
            var history = new SourceHistory(GitTestContainer.Process(GitPath, ScratchRoot, TimeSpan.Zero));

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(-1), [repo], [], None);

            Assert.Contains($"git in {repo} took longer than", change.Problem,
                StringComparison.Ordinal); // the repository, not a scratch folder
        }
    }
}
