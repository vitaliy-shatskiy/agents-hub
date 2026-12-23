using System.Diagnostics.CodeAnalysis;
using AgentsHub.Atlas;
using AgentsHub.Cli.Verbs;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Paths;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary><see cref="GitRepoFiles" /> over a real git repository. The tests sit in nested classes, each its own collection, so they run in parallel; each builds its own repository.</summary>
public abstract class GitRepoFilesTests : IDisposable
{
    private static readonly string[] Identity =
        ["-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false"];

    private static readonly string[] Shown =
    [
        ".gitignore", "dir with space/ü.ps1", "forced.log", "install.ps1", "keep.log", "nested/.gitignore",
        "nested/n.ps1", "sub/.gitignore",
        "sub/kept.ps1", "tracked.ps1"
    ];

    private readonly string _tmp = Directory.CreateTempSubdirectory("aghub-gitfiles-").FullName;

    private string Repo => Path.Combine(_tmp, "repo");

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
            TempDirs.DeleteTree(_tmp);
    }

    private void Write(string relative, string text = "# script\n")
    {
        var path = Path.Combine(Repo, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string Git(string dir, params string[] args)
    {
        var (code, output, error) = GitRun(dir, args);
        Assert.True(code == 0, $"git {string.Join(' ', args)}: {error}");
        return output.Trim();
    }

    private static (int Code, string Output, string Error) GitRun(string dir, params string[] args)
    {
        return TestGit.Run("git", dir, args);
    }

    private static void Commit(string dir)
    {
        Git(dir, [.. Identity, "commit", "-q", "-m", "fixture"]);
    }

    private void Fixture()
    {
        Directory.CreateDirectory(Repo);
        Git(Repo, "init", "-q");
        Write(".gitignore", "*.log\nbuild/\n!keep.log\nnested-ignored.ps1\n");
        Write("sub/.gitignore", "local.ps1\n");
        File.AppendAllText(Path.Combine(Repo, ".git", "info", "exclude"), ".superpowers/\n");
        var excludes = Path.Combine(_tmp, "global-excludes");
        File.WriteAllText(excludes, "global-ignored.ps1\n");
        Git(Repo, "config", "core.excludesFile", excludes);
        Write("install.ps1");
        Write("tracked.ps1");
        Write("x.log", "log\n");
        Write("keep.log", "log\n");
        Write("forced.log", "log\n");
        Write("build/b.ps1");
        Write("sub/local.ps1");
        Write("sub/kept.ps1");
        Write("sub/deep/nested-ignored.ps1");
        Write(".superpowers/big.ps1");
        Write("global-ignored.ps1");
        Write("dir with space/ü.ps1");
        Git(Repo, "add", "install.ps1", "tracked.ps1", ".gitignore", "sub/.gitignore", "sub/kept.ps1");
        Git(Repo, "add", "-f", "forced.log");
        Commit(Repo);
        var nested = Path.Combine(Repo, "nested");
        Directory.CreateDirectory(nested);
        Git(nested, "init", "-q");
        File.WriteAllText(Path.Combine(nested, ".gitignore"), "n-ignored.ps1\n");
        File.WriteAllText(Path.Combine(nested, "n.ps1"), "# n\n");
        File.WriteAllText(Path.Combine(nested, "n-ignored.ps1"), "# n\n");
    }

    private static List<string> Relative(IEnumerable<string> paths, string root)
    {
        return
        [
            .. paths.Select(p => HarnessText.Norm(p)[(HarnessText.Norm(root).TrimEnd('/').Length + 1)..])
                .Order(StringComparer.Ordinal)
        ];
    }

    private void Plain()
    {
        Directory.CreateDirectory(Repo);
        Git(Repo, "init", "-q");
        Write("a.md", "a\n");
        Git(Repo, "add", "a.md");
        Commit(Repo);
    }

    private AtlasSnapshot Snapshot()
    {
        return AtlasSnapshot.Build(new AtlasSources(new AtlasOptions(
                new HarnessOptions(Path.Combine(_tmp, "home-not-there")),
                new ProjectOptions(), 1, [new IndexRoot(Repo, 1)]), [new AllParser()], new GitRepoFiles()),
            CancellationToken.None);
    }

    private sealed class AllParser : IGraphParser
    {
        public string Name => "all-files";

        public bool Accepts(string path)
        {
            return true;
        }

        public ParseResult Parse(ParseInput input)
        {
            return ParseResult.Empty;
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part1 : GitRepoFilesTests
    {
        [Fact]
        public void List_GitRepository_WhatGitShows()
        {
            Fixture();

            var listing = new GitRepoFiles().List(Repo);

            Assert.NotNull(listing);
            Assert.Equal(Shown, Relative(listing.Files, Repo), StringComparer.Ordinal);
            Assert.All(listing.Files, f => Assert.True(Path.IsPathFullyQualified(f), f));
            Assert.Empty(listing.Problems);
        }

        [Fact]
        public void List_FolderInsideAWorkTreeNotItsTop_Null()
        {
            Fixture();

            Assert.Null(new GitRepoFiles().List(Path.Combine(Repo, "build")));
            Assert.Null(new GitRepoFiles().List(Path.Combine(Repo, "sub")));
        }

        [Fact]
        public void List_GitMissing_Throws()
        {
            Fixture();

            var ex = Assert.Throws<InvalidOperationException>(() =>
                new GitRepoFiles(Path.Combine(_tmp, "no-git.exe")).List(Repo));

            Assert.Contains("git", ex.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void CatalogRead_ThroughGit_ReadsNoIgnoredScript_KeepsTrackedAndDropsDeletedAndLinked()
        {
            Fixture();
            File.Delete(Path.Combine(Repo, "tracked.ps1"));
            var outside = Directory.CreateDirectory(Path.Combine(_tmp, "outside")).FullName;
            File.WriteAllText(Path.Combine(outside, "linked.ps1"), "# l\n");
            MemoryCardPathsTests.Junction(Path.Combine(Repo, "linked"), outside);

            var facts = ProjectCatalog
                .Read(new ProjectOptions([Repo], InstallScript: "install.ps1"), new GitRepoFiles()).For(Repo);

            Assert.Equal(["dir with space/ü.ps1", "install.ps1", "nested/n.ps1", "sub/kept.ps1"],
                Relative(facts.Scripts.Keys, Repo));
            Assert.Empty(facts.Problems);
        }

        [Fact]
        public void SnapshotBuild_ThroughGit_HoldsNoIgnoredFile()
        {
            Fixture();
            var sources = new AtlasSources(new AtlasOptions(new HarnessOptions(Path.Combine(_tmp, "home-not-there")),
                new ProjectOptions(), 1,
                [new IndexRoot(Repo, 1)]), [new AllParser()], new GitRepoFiles());

            var snapshot = AtlasSnapshot.Build(sources, CancellationToken.None);

            var read = Relative(
                snapshot.Slots.Where(s => string.Equals(s.Origin, AtlasIngest.Origin(new AllParser()), StringComparison.Ordinal)).Select(s => s.SourcePath),
                Repo);
            Assert.Equal(Shown, read, StringComparer.Ordinal);
            Assert.Empty(snapshot.Problems);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part2 : GitRepoFilesTests
    {
        private static void InnerRepo(string dir)
        {
            Directory.CreateDirectory(dir);
            Git(dir, "init", "-q");
            File.WriteAllText(Path.Combine(dir, "CLAUDE.md"), "# inner\n");
            Git(dir, "add", "CLAUDE.md");
            Commit(dir);
        }

        [Fact]
        public void List_NestedRepositoryTheTreeIgnores_ItsOwnFilesListed()
        {
            Plain();
            Write(".gitignore", "/org/inner/\n");
            var inner = Path.Combine(Repo, "org", "inner");
            Directory.CreateDirectory(inner);
            Git(inner, "init", "-q");
            Write("org/inner/CLAUDE.md", "# inner\n");
            Write("org/inner/.gitignore", "scratch/\n");
            Write("org/inner/scratch/big.md", "x\n");
            Git(inner, "add", "CLAUDE.md", ".gitignore");
            Commit(inner);

            var listing = new GitRepoFiles().List(Repo);

            Assert.NotNull(listing);
            Assert.Equal([".gitignore", "a.md", "org/inner/.gitignore", "org/inner/CLAUDE.md"],
                Relative(listing.Files, Repo));
            Assert.Empty(listing.Problems);
        }

        [Fact]
        public void List_NestedRepositoryBelowAnIgnoredFolder_ItsOwnFilesListed()
        {
            Plain();
            Write(".gitignore", "/org/\n");
            InnerRepo(Path.Combine(Repo, "org", "inner"));
            Write("org/loose.md", "x\n");

            var listing = new GitRepoFiles().List(Repo);

            Assert.NotNull(listing);
            Assert.Equal([".gitignore", "a.md", "org/inner/CLAUDE.md"], Relative(listing.Files, Repo));
            Assert.Empty(listing.Problems);
        }

        [Fact]
        public void List_BelowAnIgnoredFolder_NoJunctionNoPackageFolderFollowed()
        {
            Plain();
            Write(".gitignore", "/org/\n");
            var outside = Path.Combine(_tmp, "outside");
            InnerRepo(Path.Combine(outside, "linked-repo"));
            Directory.CreateDirectory(Path.Combine(Repo, "org"));
            MemoryCardPathsTests.Junction(Path.Combine(Repo, "org", "link"), outside);
            InnerRepo(Path.Combine(Repo, "org", "node_modules", "x"));
            InnerRepo(Path.Combine(Repo, "org", "pkg", "target", "y"));

            var listing = new GitRepoFiles().List(Repo);

            Assert.NotNull(listing);
            Assert.Equal([".gitignore", "a.md"], Relative(listing.Files, Repo));
            Assert.Empty(listing.Problems);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part3 : GitRepoFilesTests
    {
        private static List<string> Read(AtlasSnapshot snapshot, string root)
        {
            return Relative(
                snapshot.Slots.Where(s => string.Equals(s.Origin, AtlasIngest.Origin(new AllParser()), StringComparison.Ordinal)).Select(s => s.SourcePath), root);
        }

        [Fact]
        public void List_ConflictedFile_ListedOnce()
        {
            Plain();
            Git(Repo, "switch", "-q", "-c", "other");
            Write("a.md", "other\n");
            Git(Repo, [.. Identity, "commit", "-q", "-a", "-m", "other"]);
            Git(Repo, "switch", "-q", "-");
            Write("a.md", "mine\n");
            Git(Repo, [.. Identity, "commit", "-q", "-a", "-m", "mine"]);
            Assert.NotEqual(0, GitRun(Repo, [.. Identity, "merge", "-q", "other"]).Code);

            var listing = new GitRepoFiles().List(Repo);

            Assert.NotNull(listing);
            Assert.Equal(["a.md"], Relative(listing.Files, Repo));
        }

        [Fact]
        public void SnapshotBuild_CaseVariantsInTheIndex_OneSlot()
        {
            Plain();
            Git(Repo, "config", "core.ignorecase", "false");
            var blob = Git(Repo, "hash-object", "-w", "a.md");
            Git(Repo, "update-index", "--add", "--cacheinfo", $"100644,{blob},A.md");

            var read = Read(Snapshot(), Repo);

            Assert.Single(read, r => string.Equals(r, "a.md", StringComparison.OrdinalIgnoreCase));
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part4 : GitRepoFilesTests
    {
        [Fact]
        public void List_SubmoduleFolderWithNoGit_WalkedWithAProblem()
        {
            Plain();
            var head = Git(Repo, "rev-parse", "HEAD");
            Git(Repo, "update-index", "--add", "--cacheinfo", $"160000,{head},sub");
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
            Plain();
            var excludes = Path.Combine(_tmp, "global-excludes");
            File.WriteAllText(excludes, "CLAUDE.local.md\nscratch/\nignored.md\n");
            Git(Repo, "config", "core.excludesFile", excludes);
            Write("CLAUDE.local.md", "# local\n");
            Write("sub/CLAUDE.local.md", "# local\n");
            Write("scratch/CLAUDE.local.md", "# scratch\n");
            Write("ignored.md", "x\n");

            var listing = new GitRepoFiles().List(Repo);

            Assert.NotNull(listing);
            Assert.Equal(["CLAUDE.local.md", "a.md", "sub/CLAUDE.local.md"], Relative(listing.Files, Repo));
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    public sealed class NoGitRun : GitRepoFilesTests
    {
        [Fact]
        public void List_OutsideAnyWorkTree_Null()
        {
            var plain = Directory.CreateDirectory(Path.Combine(_tmp, "plain")).FullName;
            File.WriteAllText(Path.Combine(plain, "a.ps1"), "# a\n");

            Assert.Null(new GitRepoFiles().List(plain));
        }

        [Fact]
        public void OnPath_RelativeEntrySkipped_FullPathFolderFound()
        {
            // a relative folder that does hold a git.exe from the current folder (the temp folder may be on another drive: no relative path)
            var relative = "aghub-planted-" + Guid.NewGuid().ToString("N");
            var planted = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, relative)).FullName;
            try
            {
                var real = Directory.CreateDirectory(Path.Combine(_tmp, "real")).FullName;
                var exe = OperatingSystem.IsWindows() ? "git.exe" : "git";
                File.WriteAllText(Path.Combine(planted, exe), "");
                File.WriteAllText(Path.Combine(real, exe), "");
                Assert.True(File.Exists(Path.Combine(relative,
                    exe)));

                var found = ExecutablePaths.OnPath("git", string.Join(Path.PathSeparator, ".", relative, "", real));

                Assert.Equal(Path.Combine(real, exe), found);
                Assert.Null(ExecutablePaths.OnPath("git", relative));
            }
            finally
            {
                TempDirs.DeleteTree(planted);
            }
        }
    }
}