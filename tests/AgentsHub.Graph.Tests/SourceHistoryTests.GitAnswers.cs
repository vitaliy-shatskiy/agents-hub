using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Text.Json;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>What git answers, read back: a git file holding other text, the commit probe, attributes; and no git at all.</summary>
public abstract partial class SourceHistoryTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part6 : SourceHistoryTests
    {
        /// <summary>
        ///     What git prints never reaches the caller: planted text gives the hub's sentence, a hard link out is refused.
        /// </summary>
        [Theory]
        [InlineData("shallow", "plain")]
        [InlineData("packed-refs", "plain")]
        [InlineData("shallow", "hard link")]
        [InlineData("packed-refs", "hard link")]
        [InlineData("HEAD", "hard link")]
        public async Task GitFileHoldingOtherText_OnlyTheHubsSentence(string name, string how)
        {
            if (string.Equals(how, "hard link", StringComparison.Ordinal) && !OperatingSystem.IsWindows())
                Assert.Skip("the link count is checked on Windows");
            var (history, git) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("f.md", "f\n"));
            const string Marker = "PLANTED-MARKER-LINE";
            var planted = Path.Combine(repo, ".git", name);
            if (string.Equals(how, "plain", StringComparison.Ordinal))
            {
                await File.WriteAllTextAsync(planted, Marker + "\n", TestContext.Current.CancellationToken);
                Assert.Contains(Marker, RunGit(repo, null, ["log", "-1"]).Error,
                    StringComparison.Ordinal); // control: git quotes it
            }
            else
            {
                var outside = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName,
                    "planted.txt");
                await File.WriteAllTextAsync(outside, Marker + "\n", TestContext.Current.CancellationToken);
                File.Delete(planted);
                Mklink("/H", planted, outside);
                Assert.Equal(Marker + "\n",
                    await File.ReadAllTextAsync(planted, TestContext.Current.CancellationToken)); // control: the name in .git reads the file outside
            }

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(-1), [repo], [], None);

            Assert.DoesNotContain(Marker, JsonSerializer.Serialize(change), StringComparison.Ordinal);
            if (string.Equals(how, "plain", StringComparison.Ordinal))
            {
                Assert.Equal($"git could not read the repository {repo}", change.Problem);
            }
            else
            {
                Assert.Equal(
                    $"the repository {repo} has a .git/{name} that is a link or has another name: the hub reads only files of the repository's own",
                    change.Problem);
                Assert.Equal(0, git.Starts);
            }
        }

        /// <summary>git's error never reaches an exception message or an answer.</summary>
        [Fact]
        public async Task CommitProbe_GitOutputNeverInItsAnswers()
        {
            Make();
            var repo = NewRepo();
            var hash = Commit(repo, T0, "A", ("f.md", "f\n"));
            const string Marker = "PLANTED-PROBE-MARKER";
            await File.WriteAllTextAsync(Path.Combine(repo, ".git", "packed-refs"), Marker + "\n", TestContext.Current.CancellationToken);
            Assert.Contains(Marker, RunGit(repo, null, ["rev-parse", "--verify", "no-such-branch"]).Error,
                StringComparison.Ordinal); // control
            var probe = new GitCommitProbe(GitTestContainer.Process(GitPath, ScratchRoot));

            var thrown =
                await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
                    probe.RefExistsAsync(repo, "no-such-branch", None));
            var states = await probe.StatesAsync(repo, [hash, "not-a-hash"], None);

            Assert.DoesNotContain(Marker, thrown.Message, StringComparison.Ordinal);
            Assert.All(states, s => Assert.DoesNotContain(Marker, s.Why ?? "", StringComparison.Ordinal));
        }

        /// <summary>A .gitattributes in the working tree never shapes the committed diff: attributes come from the object store.</summary>
        [Fact]
        public async Task WorkingTreeAttributes_NeverShapeTheCommittedDiff()
        {
            var (history, _) = Make();
            var repo = NewRepo();
            History(repo,
                (T0, "A", [("f.md", "old\n")]),
                (T0.AddHours(2), "B", [("f.md", "new\n")]));
            await File.WriteAllTextAsync(Path.Combine(repo, ".gitattributes"), "f.md binary\n", TestContext.Current.CancellationToken);
            Assert.Contains("Binary files", Git(repo, null, "diff", "HEAD~1", "HEAD", "--", "f.md"),
                StringComparison.Ordinal); // control

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(1), [repo], [], None);

            Assert.Null(change.Problem);
            Assert.Equal("-old\n+new", Assert.Single(change.Hunks).Text);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    public sealed class NoGit : SourceHistoryTests
    {
        [Fact]
        public async Task GitUnusable_Problem()
        {
            var repo = Directory.CreateDirectory(Path.Combine(_root, "plain")).FullName;
            await File.WriteAllTextAsync(Path.Combine(repo, "f.md"), "f\n", TestContext.Current.CancellationToken);
            var options = new GitOptions(Path.Combine(_root, "no-such-git.exe"));
            var git = new GitProcess(options);

            var change =
                await new SourceHistory(git).ChangesSinceAsync(Path.Combine(repo, "f.md"), T0, [repo], [], None);

            Assert.Equal(await new GitCommitProbe(options).ProblemAsync(None), change.Problem);
            Assert.NotNull(change.Problem);
            Assert.Equal(0, git.Starts);
        }

        /// <summary>A configured path with no .git is no repository: refused before git runs (git never looks for one itself).</summary>
        [Fact]
        [Trait("Category", "Integration")] // the hub's own git check starts git first
        public async Task NotARepository_Problem_NeverThrows()
        {
            var (history, git) = Make();
            var plain = Directory.CreateDirectory(Path.Combine(_root, "plain")).FullName;
            await File.WriteAllTextAsync(Path.Combine(plain, "f.md"), "f\n", TestContext.Current.CancellationToken);

            var change = await history.ChangesSinceAsync(Path.Combine(plain, "f.md"), T0, [plain], [], None);

            Assert.Equal(
                $"the repository {plain} has no .git: the hub reads only a repository with a .git directory of its own",
                change.Problem);
            Assert.Empty(change.Commits);
            Assert.Equal(0, git.Starts);
        }

        /// <summary>git 2.45 or later is started (GIT_NO_LAZY_FETCH); an answer that names no version is refused.</summary>
        [Theory]
        [InlineData("git version 2.54.0.windows.1", true)]
        [InlineData("git version 2.45.0\n", true)]
        [InlineData("git version 3.0.0", true)]
        [InlineData("git version 2.44.2", false)]
        [InlineData("git version 1.99.9", false)]
        [InlineData("hub version 9.9", false)]
        public void GitVersion_245OrLater(string answer, bool started)
        {
            Assert.Equal(started, GitProcess.VersionProblem("git", answer) is null);
        }

        /// <summary>A named pipe answering the hub's open gets an anonymous token only (SECURITY_SQOS_PRESENT).</summary>
        [Fact]
        public async Task Opens_AnonymousToWhateverAnswers()
        {
            if (!OperatingSystem.IsWindows())
                Assert.Skip("named pipes and impersonation are Windows'");
            var ct = TestContext.Current.CancellationToken;
            var name = "aghub-sqos-" + Guid.NewGuid().ToString("N");
            using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1);
            var connected = server.WaitForConnectionAsync(ct);
            using var client = SourceHistory.OpenRaw($@"\\.\pipe\{name}");
            Assert.False(client.IsInvalid);
            await connected.WaitAsync(TestTimeouts.Hang, ct);

            var refused = Assert.ThrowsAny<IOException>(() => server.GetImpersonationUserName());

            Assert.Equal(1347,
                refused.HResult & 0xFFFF); // ERROR_CANT_OPEN_ANONYMOUS: what the server holds is an anonymous token
        }
    }
}
