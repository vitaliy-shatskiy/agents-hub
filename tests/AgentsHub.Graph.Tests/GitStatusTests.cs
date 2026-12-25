using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     The git status read after an upgrade: a failure is the hub's sentence with git's exit code, never git's words or a
///     silent "unknown". The heads the real git answers: <see cref="CommitHistoryTests" />.
/// </summary>
public abstract class GitStatusTests : IDisposable
{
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

        /// <summary>git's answer to <c>rev-parse HEAD</c>: a hash, exit 1 without a word (no commit yet), or a failure.</summary>
        [Theory]
        [InlineData("56d0ee82f4f823c17079e107514b98da7edb9e18\n", 0, "56d0ee82f4f823c17079e107514b98da7edb9e18", null, false)]
        [InlineData("", 1, null, null, true)]
        [InlineData("", 128, null, "(git exit code 128)", false)]
        [InlineData("", unchecked((int)0xC0000142), null, "(git exit code 0xC0000142)", false)]
        [InlineData("not a hash\n", 0, null, "(git exit code 0)", false)]
        public async Task Status_GitsAnswerAboutHead_HashNoCommitYetOrTheExitCode(string output, int code, string? head,
            string? problem, bool noCommitYet)
        {
            var repo = GitSkeleton.Make(Path.Combine(_root, "repo"));
            var git = new RecordedGit(_root)
            { Answers = { ["rev-parse"] = new RecordedAnswer(output, code, code > 1 ? "fatal: PLANTED" : "") } };

            var report = await ((IGitStatus)new SourceHistory(git)).ReadAsync([repo], None);

            var read = Assert.Single(report.Repositories);
            Assert.Equal((head, noCommitYet), (read.Head, read.NoCommitYet));
            Assert.Equal(problem is null ? null : $"git could not read the repository {repo} {problem}", read.Problem);
        }

        [Fact]
        public async Task Status_AGitdirRedirect_RefusedBeforeGitRuns()
        {
            var git = new RecordedGit(_root);
            var repo = Directory.CreateDirectory(Path.Combine(_root, "redirect")).FullName;
            await File.WriteAllTextAsync(Path.Combine(repo, ".git"), "gitdir: C:\\elsewhere\\.git\n", None);

            var report = await ((IGitStatus)new SourceHistory(git)).ReadAsync([repo], None);

            Assert.StartsWith($"the repository {repo} has a .git file", Assert.Single(report.Repositories).Problem,
                StringComparison.Ordinal);
            Assert.Empty(git.Asked);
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
        // the container's own refusal of a repository nobody granted, as the exit code of a git inside it
        [Fact]
        public async Task Status_AnUngrantedRepository_FailsWithGitsExitCode()
        {
            if (GitOnPath.Value is null)
                Assert.Skip("git is not installed here");
            var closed = Directory.CreateDirectory(Path.Combine(_root, "closed")).FullName;
            EmptyGitRepo.CopyInto(closed);
            IGitStatus status = new SourceHistory(await GitTestContainer.StartedAsync(None));

            var report = await status.ReadAsync([closed], None);

            Assert.Null(report.Problem);
            Assert.Matches(
                $"^git could not read the repository {Regex.Escape(closed)} \\(git exit code [0-9xA-F]+\\)$",
                Assert.Single(report.Repositories).Problem);
        }

        // a failed start-up self-check of the real container carries git's exit code
        [Fact]
        public async Task Status_SelfCheckFails_TheProblemCarriesTheExitCode_NoRepositoryRead()
        {
            if (GitOnPath.Value is null)
                Assert.Skip("git is not installed here");
            IGitStatus status = new SourceHistory(new GitProcess(new GitOptions(GitOnPath.Value, Scratch),
                GitTestContainer.Name, TestTimeouts.Hang, grantScratch: false));

            var report = await status.ReadAsync([GitSkeleton.Make(Path.Combine(_root, "repo"))], None);

            Assert.Matches("cannot read the hub's scratch folder from its container \\(exit code [0-9xA-F]+\\)",
                report.Problem);
            Assert.Empty(report.Repositories);
        }
    }
}
