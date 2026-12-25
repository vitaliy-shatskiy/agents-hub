using AgentsHub.Cli.Verbs;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>
///     <see cref="GitRepoFiles" /> over real git repositories: what git itself calls shown, ignored, nested or in conflict.
///     What the catalog and the Atlas snapshot make of a listing is checked over a fake one (ProjectCatalogListingTests,
///     AtlasSnapshotListingTests).
/// </summary>
[Trait("Category", "Integration")]
public sealed class GitRepoFilesTests(GitListingWorld world) : IClassFixture<GitListingWorld>, IDisposable
{
    private readonly string _tmp = Directory.CreateTempSubdirectory("aghub-gitfiles-").FullName;

    private string Repo => Path.Combine(_tmp, "repo");

    public void Dispose()
    {
        TempDirs.DeleteTree(_tmp);
    }

    private void Write(string relative, string text = "# script\n")
    {
        GitListingWorld.Write(Repo, relative, text);
    }

    private static List<string> Relative(IEnumerable<string> paths, string root)
    {
        return
        [
            .. paths.Select(p => HarnessText.Norm(p)[(HarnessText.Norm(root).TrimEnd('/').Length + 1)..])
                .Order(StringComparer.Ordinal)
        ];
    }

    [Fact]
    public void List_GitRepository_WhatGitShows()
    {
        var listing = new GitRepoFiles().List(world.Rich);

        Assert.NotNull(listing);
        Assert.Equal([
            ".gitignore", "dir with space/ü.ps1", "forced.log", "install.ps1", "keep.log", "nested/.gitignore",
            "nested/n.ps1", "sub/.gitignore", "sub/kept.ps1", "tracked.ps1"
        ], Relative(listing.Files, world.Rich), StringComparer.Ordinal);
        Assert.All(listing.Files, f => Assert.True(Path.IsPathFullyQualified(f), f));
        Assert.Empty(listing.Problems);
    }

    [Fact]
    public void List_NestedRepositoryTheTreeIgnores_ItsOwnFilesListed()
    {
        world.PlainInto(Repo);
        Write(".gitignore", "/org/inner/\n");
        world.InnerInto(Path.Combine(Repo, "org", "inner"));
        Write("org/inner/.gitignore", "scratch/\n");
        Write("org/inner/scratch/big.md", "x\n");

        var listing = new GitRepoFiles().List(Repo);

        Assert.NotNull(listing);
        Assert.Equal([".gitignore", "a.md", "org/inner/.gitignore", "org/inner/CLAUDE.md"],
            Relative(listing.Files, Repo));
        Assert.Empty(listing.Problems);
    }

    [Fact]
    public void List_NestedRepositoryBelowAnIgnoredFolder_ItsOwnFilesListed()
    {
        world.PlainInto(Repo);
        Write(".gitignore", "/org/\n");
        world.InnerInto(Path.Combine(Repo, "org", "inner"));
        Write("org/loose.md", "x\n");

        var listing = new GitRepoFiles().List(Repo);

        Assert.NotNull(listing);
        Assert.Equal([".gitignore", "a.md", "org/inner/CLAUDE.md"], Relative(listing.Files, Repo));
        Assert.Empty(listing.Problems);
    }

    [Fact]
    public void List_BelowAnIgnoredFolder_NoJunctionNoPackageFolderFollowed()
    {
        world.PlainInto(Repo);
        Write(".gitignore", "/org/\n");
        var outside = Path.Combine(_tmp, "outside");
        world.InnerInto(Path.Combine(outside, "linked-repo"));
        Directory.CreateDirectory(Path.Combine(Repo, "org"));
        TestLinks.Junction(Path.Combine(Repo, "org", "link"), outside);
        world.InnerInto(Path.Combine(Repo, "org", "node_modules", "x"));
        world.InnerInto(Path.Combine(Repo, "org", "pkg", "target", "y"));

        var listing = new GitRepoFiles().List(Repo);

        Assert.NotNull(listing);
        Assert.Equal([".gitignore", "a.md"], Relative(listing.Files, Repo));
        Assert.Empty(listing.Problems);
    }

    /// <summary>A file in conflict stands in the index once per side.</summary>
    [Fact]
    public void List_ConflictedFile_ListedOnce()
    {
        world.PlainInto(Repo);
        var sides = string.Concat(Enumerable.Range(1, 3).Select(s => $"100644 {GitListingWorld.PlainBlob} {s}\ta.md\n"));
        TestGit.Checked("git", Repo, ["update-index", "--index-info"], input: $"0 {new string('0', 40)}\ta.md\n{sides}");
        Assert.Equal("a.md\na.md\na.md\n", TestGit.Checked("git", Repo, ["ls-files", "--cached"])); // control

        var listing = new GitRepoFiles().List(Repo);

        Assert.NotNull(listing);
        Assert.Equal(["a.md"], Relative(listing.Files, Repo));
    }

    [Fact]
    public void List_SubmoduleFolderWithNoGit_WalkedWithAProblem()
    {
        world.PlainInto(Repo);
        TestGit.Checked("git", Repo,
            ["update-index", "--add", "--cacheinfo", $"160000,{new string('1', 40)},sub"]);
        Write("sub/s.md", "s\n");

        var listing = new GitRepoFiles().List(Repo);

        Assert.NotNull(listing);
        Assert.Equal(["a.md", "sub/s.md"], Relative(listing.Files, Repo));
        Assert.Contains(listing.Problems,
            p => p.Contains("no .git", StringComparison.Ordinal) && p.Contains("walked", StringComparison.Ordinal));
    }

    [Fact]
    public void List_IgnoredClaudeLocalMd_KeptOutsideAnIgnoredFolder()
    {
        world.PlainInto(Repo);
        GitListingWorld.GlobalExcludes(Repo, Path.Combine(_tmp, "global-excludes"),
            "CLAUDE.local.md\nscratch/\nignored.md\n");
        Write("CLAUDE.local.md", "# local\n");
        Write("sub/CLAUDE.local.md", "# local\n");
        Write("scratch/CLAUDE.local.md", "# scratch\n");
        Write("ignored.md", "x\n");

        var listing = new GitRepoFiles().List(Repo);

        Assert.NotNull(listing);
        Assert.Equal(["CLAUDE.local.md", "a.md", "sub/CLAUDE.local.md"], Relative(listing.Files, Repo));
    }
}
