using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>Links and git directories that would lead outside the granted repositories.</summary>
public abstract partial class SourceHistoryTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part4 : SourceHistoryTests
    {
        /// <summary>Moves a directory away and leaves a link to it in its place.</summary>
        private static void Relink(string path, string movedTo)
        {
            Directory.Move(path, movedTo);
            Link(path, movedTo);
        }

        /// <summary>A folder swapped for a junction after the path check: the read is refused.</summary>
        [Fact]
        public async Task FolderSwappedForAJunction_BeforeTheOpen_Problem_NoOutsideBytes()
        {
            var (_, git) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", (Path.Combine("sub", "f.md"), "inside\n"));
            var outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
            await File.WriteAllTextAsync(Path.Combine(outside, "f.md"), "OUTSIDE-SECRET-BYTES\n", TestContext.Current.CancellationToken);
            var swapped = false;
            var history = new SourceHistory(git)
            {
                BeforeOpen = () =>
                {
                    TempDirs.DeleteTree(Path.Combine(repo, "sub"));
                    Link(Path.Combine(repo, "sub"), outside);
                    swapped = true;
                    return Task.CompletedTask;
                }
            };

            var change =
                await history.ChangesSinceAsync(Path.Combine(repo, "sub", "f.md"), T0.AddHours(-1), [repo], [], None);

            Assert.True(swapped);
            Assert.Equal("OUTSIDE-SECRET-BYTES\n",
                await File.ReadAllTextAsync(Path.Combine(repo, "sub", "f.md"), TestContext.Current.CancellationToken)); // control: the path leads outside now
            Assert.StartsWith("not a working file the hub reads", change.Problem, StringComparison.Ordinal);
            Assert.DoesNotContain("OUTSIDE-SECRET", JsonSerializer.Serialize(change), StringComparison.Ordinal);
            Assert.Equal(0, git.Starts);
        }

        /// <summary>The configured repository path is a junction, or a folder above it is: refused before git runs.</summary>
        [Fact]
        public async Task RootThroughALink_Problem_NoGitStarted()
        {
            var (history, git) = Make();
            var real = NewRepo(Path.Combine("parent", "repo"));
            Commit(real, T0, "A", ("f.md", "f\n"));
            var linkedRoot = Path.Combine(_root, "linked-repo");
            Link(linkedRoot, real);
            var linkedParent = Path.Combine(_root, "linked-parent");
            Link(linkedParent, Path.Combine(_root, "parent"));

            foreach (var root in new[] { linkedRoot, Path.Combine(linkedParent, "repo") })
            {
                Assert.True(File.Exists(Path.Combine(root, ".git",
                    "HEAD"))); // control: the configured path leads to the repository
                var change =
                    await history.ChangesSinceAsync(Path.Combine(root, "f.md"), T0.AddHours(-1), [root], [], None);
                Assert.Contains("its configured path", change.Problem, StringComparison.Ordinal);
                Assert.Empty(change.Commits);
            }

            Assert.Equal(0, git.Starts);
            // control: the repository at its own path is read
            Assert.Null((await history.ChangesSinceAsync(Path.Combine(real, "f.md"), T0.AddHours(-1), [real], [], None))
                .Problem);
        }

        /// <summary>A link inside .git, an alternates file or a config include is refused before git runs.</summary>
        [Theory]
        [InlineData("dotgit", "link or junction")]
        [InlineData("objects", "link or junction")]
        [InlineData("refs", "link or junction")]
        [InlineData("pack", "link or junction")]
        [InlineData("loose", "link or junction")]
        [InlineData("alternates", "alternates")]
        [InlineData("include", "include")]
        [InlineData("includeIf", "include")]
        [InlineData("INCLUDE-after-a-header", "include")]
        public async Task GitDirectoryReachingOutside_Problem_NoGitStarted(string how, string problem)
        {
            var (history, git) = Make();
            var repo = NewRepo();
            Commit(repo, T0, "A", ("f.md", "f\n"));
            var dotGit = Path.Combine(repo, ".git");
            var moved = Path.Combine(_root, "moved");
            switch (how)
            {
                case "dotgit":
                    Relink(dotGit, moved);
                    break;
                case "objects":
                    Relink(Path.Combine(dotGit, "objects"), moved);
                    break;
                case "refs":
                    Relink(Path.Combine(dotGit, "refs"), moved);
                    break;
                case "pack":
                    Relink(Path.Combine(dotGit, "objects", "pack"), moved);
                    break;
                case "loose":
                    Relink(
                        Directory.EnumerateDirectories(Path.Combine(dotGit, "objects"))
                            .First(d => Path.GetFileName(d).Length == 2), moved);
                    break;
                case "alternates":
                    var other = NewRepo("other");
                    Commit(other, T0, "O", ("o.md", "o\n"));
                    await File.WriteAllTextAsync(Path.Combine(dotGit, "objects", "info", "alternates"),
                        Path.Combine(other, ".git", "objects").Replace('\\', '/') + "\n", TestContext.Current.CancellationToken);
                    break;
                default:
                    var included = Path.Combine(_root, "included.cfg");
                    await File.WriteAllTextAsync(included, "[user]\n\tname = included\n", TestContext.Current.CancellationToken);
                    var header = how switch
                    {
                        "include" => "[include]",
                        "includeIf" => $"[includeIf \"gitdir/i:{repo.Replace('\\', '/')}/\"]",
                        _ => "[core][INCLUDE]"
                    };
                    await File.AppendAllTextAsync(Path.Combine(dotGit, "config"),
                        $"{header}\n\tpath = {included.Replace('\\', '/')}\n", TestContext.Current.CancellationToken);
                    Assert.Equal("included",
                        Git(repo, null, "config", "user.name").Trim()); // control: git reads the included file
                    break;
            }

            Assert.Equal("f\n",
                Git(repo, null, "show", "HEAD:f.md")); // control: git still reads the repository this way

            var change = await history.ChangesSinceAsync(Path.Combine(repo, "f.md"), T0.AddHours(-1), [repo], [], None);

            Assert.Contains(problem, change.Problem, StringComparison.Ordinal);
            Assert.Empty(change.Commits);
            Assert.Equal(0, git.Starts);
        }
    }
}
