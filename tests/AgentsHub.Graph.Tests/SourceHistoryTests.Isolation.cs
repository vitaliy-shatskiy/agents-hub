using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>The git runs isolated from the repository: scratch folders, hooks, held folders, config and transports.</summary>
public abstract partial class SourceHistoryTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part5 : SourceHistoryTests
    {
        /// <summary>git's exit code, run as <see cref="Git" /> runs it.</summary>
        private static int GitExit(string dir, params string[] args)
        {
            return RunGit(dir, null, args).Code;
        }

        /// <summary>A repository planted in the scratch folder never applies its filter to the uncommitted diff.</summary>
        [Fact]
        public async Task RepositoryPlantedInTheScratchFolder_NeverApplies()
        {
            var (_, git) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("f.md", "line1\n"));
            await File.WriteAllTextAsync(Path.Combine(repo, "f.md"), "line1\nline2\n", TestContext.Current.CancellationToken);
            var marker = Path.Combine(_root, "planted-filter-ran.txt");
            string? scratch = null;
            var history = new SourceHistory(git)
            {
                BeforeDiff = async s =>
                {
                    scratch = s;
                    Git(s, null, "init", "-q");
                    Git(s, null, "config", "filter.planted.clean", $"echo ran >> '{marker.Replace('\\', '/')}'; cat");
                    await File.WriteAllTextAsync(Path.Combine(s, ".gitattributes"), "* filter=planted\n", TestContext.Current.CancellationToken);
                    Assert.Equal(1,
                        GitExit(s, "diff", "--no-index", "--", "a",
                            "b")); // control: plain git in that folder runs the filter
                    Assert.True(File.Exists(marker), "the control filter did not run: the test proves nothing");
                    File.Delete(marker);
                }
            };

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(-1), [repo], [], None);

            Assert.NotNull(scratch);
            Assert.Null(change.Problem);
            Assert.False(File.Exists(marker), "the planted repository's filter ran");
            Assert.Contains("+line2", Assert.Single(change.Uncommitted).Text, StringComparison.Ordinal);
            Assert.False(Directory.Exists(scratch));
        }

        /// <summary>A bare repository is never read as one (<c>safe.bareRepository=explicit</c>).</summary>
        [Fact]
        public async Task BareRepository_RefusedByEveryGitCall()
        {
            var (_, git) = Make();
            var bare = Directory.CreateDirectory(Path.Combine(_root, "bare.git")).FullName;
            Git(bare, null, "init", "-q", "--bare");
            Assert.Equal(".", Git(bare, null, "rev-parse", "--git-dir").Trim()); // control: plain git takes it

            var answer = await git.RunLinesAsync(bare, ["rev-parse", "--git-dir"], 10, SourceHistoryLimits.MaxLineChars,
                None);

            Assert.NotEqual(0, answer.Code);
            Assert.Contains("not a git repository", answer.Error, StringComparison.Ordinal);
        }

        /// <summary>Every git call gets a fresh empty hooks folder, removed after; without a scratch folder no git starts.</summary>
        [Fact]
        public async Task ScratchAndHooks_FreshFoldersInTheConfiguredRoot_RemovedAfter()
        {
            var (_, git) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("f.md", "line1\n"));
            await File.WriteAllTextAsync(Path.Combine(repo, "f.md"), "line1\nline2\n", TestContext.Current.CancellationToken);
            var hooks = new List<string>();
            for (var i = 0; i < 2; i++)
            {
                var answer = await git.RunLinesAsync(repo, ["config", "--get", "core.hooksPath"], 10,
                    SourceHistoryLimits.MaxLineChars, None);
                var path = Path.GetFullPath(Assert.Single(answer.Lines));
                Assert.Equal(ScratchRoot, Path.GetDirectoryName(path));
                Assert.False(Directory.Exists(path));
                hooks.Add(path);
            }

            Assert.NotEqual(hooks[0], hooks[1], StringComparer.Ordinal);
            string? scratch = null;
            var history = new SourceHistory(git)
            {
                BeforeDiff = s =>
                {
                    scratch = s;
                    Assert.Equal(["a", "b"],
                        Directory.EnumerateFileSystemEntries(s).Select(e => Path.GetFileName(e)).Order(StringComparer.Ordinal),
                        StringComparer.Ordinal);
                    return Task.CompletedTask;
                }
            };

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(-1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Equal(ScratchRoot, Path.GetDirectoryName(scratch));
            Assert.Empty(Directory.EnumerateFileSystemEntries(ScratchRoot));
            Assert.NotNull(new GitOptions(GitPath).Problem());
            Assert.NotNull(new GitOptions(GitPath, "relative").Problem());
        }

        /// <summary>On Windows the repository and .git folders are held open for the call: no rename while it runs.</summary>
        [Fact]
        public async Task RepositoryFolders_HeldForTheCall()
        {
            if (!OperatingSystem.IsWindows())
                Assert.Skip("a folder held open blocks a rename on Windows only");
            var (_, git) = Make();
            var repo = NewRepo(Path.Combine("above", "repo"));
            Commit(repo, T0, "A", ("f.md", "f\n"));
            var blocked = new List<string>();
            var history = new SourceHistory(git)
            {
                BeforeOpen = () =>
                {
                    foreach (var folder in new[]
                             {
                                 Path.Combine(_root, "above"), repo, Path.Combine(repo, ".git"),
                                 Path.Combine(repo, ".git", "objects"),
                                 Path.Combine(repo, ".git", "objects", "pack"), Path.Combine(repo, ".git", "refs")
                             })
                        try
                        {
                            Directory.Move(folder, folder + "-moved");
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            blocked.Add(Path.GetFileName(folder));
                        }

                    return Task.CompletedTask;
                }
            };

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(-1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Equal(["above", "repo", ".git", "objects", "pack", "refs"], blocked);
            Directory.Move(repo, repo + "-moved"); // control: nothing is held after the call
        }

        /// <summary>A .git that appears between the check and the open is never used.</summary>
        [Fact]
        public async Task NoGitDirectory_OneMadeAfterTheCheck_NeverUsed()
        {
            var (_, git) = Make();
            var source = NewRepo("source");
            Commit(source, T0, "PLANTED", ("f.md", "f\n"));
            var plain = Directory.CreateDirectory(Path.Combine(_root, "plain")).FullName;
            await File.WriteAllTextAsync(Path.Combine(plain, "f.md"), "f\n", TestContext.Current.CancellationToken);
            var history = new SourceHistory(git)
            {
                BeforeOpen = () =>
                {
                    Directory.Move(Path.Combine(source, ".git"), Path.Combine(plain, ".git"));
                    return Task.CompletedTask;
                }
            };

            var change =
                await history.ChangesSinceAsync(Path.Combine(plain, "f.md"), T0.AddHours(-1), [plain], [], None);

            Assert.Contains("no .git", change.Problem, StringComparison.Ordinal);
            Assert.Empty(change.Commits);
            Assert.Equal(0, git.Starts);
        }

        /// <summary>Every repository call names its .git (GIT_DIR): git never looks for a repository itself.</summary>
        [Fact]
        public async Task RepositoryCalls_NameTheirGitDirectory()
        {
            var (_, git) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("f.md", "f\n"));
            Assert.Equal(".git",
                Git(repo, null, "rev-parse", "--git-dir").Trim()); // control: git left to itself finds it

            var answer = await git.RunLinesAsync(repo, ["rev-parse", "--git-dir"], 10, SourceHistoryLimits.MaxLineChars,
                None);

            Assert.Equal(0, answer.Code);
            var named = Assert.Single(answer.Lines);
            Assert.True(Path.IsPathFullyQualified(named), $"git found '{named}' itself");
            Assert.Equal(Path.Combine(repo, ".git"), Path.GetFullPath(named));
        }

        /// <summary>A hard-linked working file may be a file outside: refused, none of its bytes read.</summary>
        [Fact]
        public async Task HardLinkedWorkingFile_Problem_NoOutsideBytes()
        {
            if (!OperatingSystem.IsWindows())
                Assert.Skip("the link count is checked on Windows");
            var (history, git) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("f.md", "inside\n"));
            var outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
            await File.WriteAllTextAsync(Path.Combine(outside, "secret.txt"), "OUTSIDE-HARDLINK-BYTES\n", TestContext.Current.CancellationToken);
            File.Delete(Path.Combine(repo, "f.md"));
            Mklink("/H", Path.Combine(repo, "f.md"), Path.Combine(outside, "secret.txt"));
            Assert.Equal("OUTSIDE-HARDLINK-BYTES\n",
                await File.ReadAllTextAsync(Path.Combine(repo, "f.md"), TestContext.Current.CancellationToken)); // control: the name inside reads the file outside

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(-1), [repo], [], None);

            Assert.StartsWith("not a working file the hub reads", change.Problem, StringComparison.Ordinal);
            Assert.DoesNotContain("OUTSIDE-HARDLINK", JsonSerializer.Serialize(change), StringComparison.Ordinal);
            Assert.Equal(0, git.Starts);
        }

        /// <summary>A file swapped for a link after the walk is refused and the target is never opened.</summary>
        [Fact]
        public async Task WorkingFileSwappedForALink_TargetNeverOpened()
        {
            var (_, git) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("f.md", "inside\n"));
            var target = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName, "locked.txt");
            await File.WriteAllTextAsync(target, "OUTSIDE\n", TestContext.Current.CancellationToken);
            try
            {
                File.CreateSymbolicLink(Path.Combine(_root, "link-probe"), target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Assert.Skip($"this account cannot make file links here: {ex.Message}");
            }

            using var locked = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var history = new SourceHistory(git)
            {
                BeforeOpen = () =>
                {
                    File.Delete(Path.Combine(repo, "f.md"));
                    File.CreateSymbolicLink(Path.Combine(repo, "f.md"), target);
                    return Task.CompletedTask;
                }
            };

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(-1), [repo], [], None);

            Assert.StartsWith("not a working file the hub reads", change.Problem, StringComparison.Ordinal);
            Assert.Equal(0, git.Starts);
        }

        /// <summary>No system or global git config is read; the hub's options come on the command line.</summary>
        [Fact]
        public async Task NoSystemOrGlobalConfig()
        {
            var (_, git) = Make();
            var repo = NewRepo();
            var plain = Git(repo, null, "config", "--list", "--show-scope")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (!plain.Any(l =>
                    l.StartsWith("system\t", StringComparison.Ordinal) ||
                    l.StartsWith("global\t", StringComparison.Ordinal)))
                Assert.Skip("this machine has no system or global git config to leave out");

            var answer = await git.RunLinesAsync(repo, ["config", "--list", "--show-scope"], 1000,
                SourceHistoryLimits.MaxLineChars, None);

            Assert.Equal(0, answer.Code);
            Assert.Contains(answer.Lines, l => l.StartsWith("local\t", StringComparison.Ordinal));
            Assert.All(answer.Lines,
                l => Assert.True(
                    l.StartsWith("local\t", StringComparison.Ordinal) ||
                    l.StartsWith("command\t", StringComparison.Ordinal), l));
        }

        /// <summary>Every transport is off on the command line, over a repository config that allows it.</summary>
        [Fact]
        public async Task EveryProtocolNever_OverTheRepositorysConfig()
        {
            var (_, git) = Make();
            var repo = NewRepo();
            string[] protocols = ["ext", "fd", "file", "ftp", "ftps", "git", "http", "https", "ssh"];
            foreach (var protocol in protocols)
                Git(repo, null, "config", $"protocol.{protocol}.allow", "always");

            foreach (var protocol in protocols)
            {
                var answer = await git.RunLinesAsync(repo, ["config", "--get", $"protocol.{protocol}.allow"], 10,
                    SourceHistoryLimits.MaxLineChars, None);
                Assert.Equal("never", Assert.Single(answer.Lines));
            }
        }

        /// <summary>No transport starts, whatever a repository allows: a helper scheme it allows by name is refused too.</summary>
        [Fact]
        public async Task NoTransport_EvenOneTheRepositoryAllows()
        {
            var (_, git) = Make();
            var repo = NewRepo();
            Git(repo, null, "config", "protocol.hubtest.allow", "always");

            var answer = await git.RunLinesAsync(repo, ["ls-remote", "hubtest::nowhere"], 10,
                SourceHistoryLimits.MaxLineChars, None);

            Assert.NotEqual(0, answer.Code);
            Assert.Contains("transport 'hubtest' not allowed", answer.Error, StringComparison.Ordinal);
        }
    }
}
