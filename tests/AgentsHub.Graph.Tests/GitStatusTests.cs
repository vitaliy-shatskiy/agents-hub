using System.Diagnostics.CodeAnalysis;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     The git status read after an upgrade: a failure is the hub's sentence with git's exit code, never git's words or a
///     silent "unknown".
/// </summary>
public abstract class GitStatusTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly string? GitPath = GitOnPath.Value;

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-gitstatus-").FullName;

    private static CancellationToken None => TestContext.Current.CancellationToken;

    private string Scratch => Path.Combine(_root, "hub-data", "git-scratch");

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

    private string NewRepo(string name, bool grant = true)
    {
        var repo = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        EmptyGitRepo.CopyInto(repo);
        if (grant)
            GitTestContainer.Grant(repo);
        return repo;
    }

    private IGitStatus InContainer(bool grantScratch = true)
    {
        if (GitPath is null)
            Assert.Skip("git is not installed here");
        return new SourceHistory(new GitProcess(new GitOptions(GitPath, Scratch), GitTestContainer.Name, TestTimeouts.Hang,
            grantScratch: grantScratch));
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    public sealed class NoGit : GitStatusTests
    {
        [Fact]
        public async Task Status_NoGitPathConfigured_TheConfigurationsSentence_NoRepositoryRead()
        {
            var repo = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
            IGitStatus status = new SourceHistory(new GitOptions(null, Scratch));

            var report = await status.ReadAsync([repo], None);

            Assert.Equal("no git path is configured: commits are not probed (git is never looked up on PATH)",
                report.Problem);
            Assert.Empty(report.Repositories);
        }

        [Fact]
        public async Task Status_GitMissing_NamesThePath()
        {
            var missing = Path.Combine(_root, "no-such-git.exe");
            IGitStatus status = new SourceHistory(new GitOptions(missing, Scratch));

            var report = await status.ReadAsync([_root], None);

            Assert.Equal($"git path '{missing}' does not exist", report.Problem);
        }

        /// <summary><c>aghub install</c> grants the same literal SID on each repository's .git (InstallContext.ContainerSid).</summary>
        [Fact]
        public void ContainerSid_IsTheOneTheInstallerGrants()
        {
            if (OperatingSystem.IsWindows())
                Assert.Equal(
                    "S-1-15-2-393195090-1238225990-1630286969-4120089344-1837727574-1005743114-3784374311",
                    GitContainer.SidOf(GitProcess.ContainerName).Value);
            else
                Assert.Skip("the container is Windows'");
        }

        [Fact]
        public void ExitCodeText_AProcessCodeInDecimal_AStatusInHex()
        {
            Assert.Equal("128", GitProcess.ExitCodeText(128));
            Assert.Equal("0xC0000142", GitProcess.ExitCodeText(unchecked((int)0xC0000142)));
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Container : GitStatusTests
    {
        /// <summary>One commit of one file; its hash.</summary>
        private static string Commit(string repo)
        {
            File.WriteAllText(Path.Combine(repo, "a.md"), "a\n");
            TestGit.Checked(GitPath!, repo, ["add", "--", "a.md"]);
            TestGit.Checked(GitPath!, repo,
                ["-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "A"],
                T0);
            return TestGit.Checked(GitPath!, repo, ["rev-parse", "HEAD"]).Trim();
        }

        [Fact]
        public async Task Status_UsableGit_ReadsHeadOfEachRepository_AnUngrantedOneFailsWithGitsExitCode()
        {
            var status = InContainer();
            var (read, closed) = (NewRepo("read"), NewRepo("closed", false));
            var head = Commit(read);
            Commit(closed);

            var report = await status.ReadAsync([read, closed], None);

            Assert.Null(report.Problem);
            Assert.Equal((read, head, (string?)null), (report.Repositories[0].Repository,
                report.Repositories[0].Head, report.Repositories[0].Problem));
            Assert.Null(report.Repositories[1].Head);
            Assert.Matches(
                $"^git could not read the repository {System.Text.RegularExpressions.Regex.Escape(closed)} \\(git exit code [0-9xA-F]+\\)$",
                report.Repositories[1].Problem);
        }

        /// <summary>A fresh <c>git init</c> has no commit: git exits 1, which is no failure.</summary>
        [Fact]
        public async Task Status_ARepositoryWithNoCommit_NoCommitYet_NoProblem()
        {
            var status = InContainer();
            var repo = NewRepo("unborn");

            var report = await status.ReadAsync([repo], None);

            Assert.Null(report.Problem);
            Assert.Equal((repo, (string?)null, (string?)null, true), (report.Repositories[0].Repository,
                report.Repositories[0].Head, report.Repositories[0].Problem, report.Repositories[0].NoCommitYet));
        }

        [Fact]
        public async Task Status_AGitdirRedirect_RefusedBeforeGitRuns()
        {
            var status = InContainer();
            var repo = Directory.CreateDirectory(Path.Combine(_root, "redirect")).FullName;
            await File.WriteAllTextAsync(Path.Combine(repo, ".git"), "gitdir: C:\\elsewhere\\.git\n", None);

            var report = await status.ReadAsync([repo], None);

            Assert.Null(report.Repositories[0].Head);
            Assert.NotNull(report.Repositories[0].Problem);
            Assert.DoesNotContain("git exit code", report.Repositories[0].Problem, StringComparison.Ordinal);
        }

        /// <summary>A failed start-up self-check carries git's exit code.</summary>
        [Fact]
        public async Task Status_SelfCheckFails_TheProblemCarriesTheExitCode_NoRepositoryRead()
        {
            var status = InContainer(false);
            var repo = NewRepo("repo");

            var report = await status.ReadAsync([repo], None);

            Assert.Matches("cannot read the hub's scratch folder from its container \\(exit code [0-9xA-F]+\\)",
                report.Problem);
            Assert.Empty(report.Repositories);
        }
    }
}
