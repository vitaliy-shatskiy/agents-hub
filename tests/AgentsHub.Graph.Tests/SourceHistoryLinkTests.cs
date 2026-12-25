using System.Text.Json;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>Links and git folders that lead outside the repository are refused before git is asked anything.</summary>
/// <remarks>Integration: only the file system shows what a link, a second name or an open folder does. No git runs.</remarks>
[Trait("Category", "Integration")]
public sealed class SourceHistoryLinkTests : IDisposable
{
    private const string Refused = "not a working file the hub reads";
    private const string OutsideText = "OUTSIDE-SECRET-BYTES\n";

    private static readonly DateTimeOffset Since = RecordedChange.Since;

    private readonly RecordedGit _git;
    private readonly string _outside;
    private readonly string _repo;
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-links-").FullName;

    public SourceHistoryLinkTests()
    {
        _repo = GitSkeleton.Make(Path.Combine(_root, "above", "repo"));
        Directory.CreateDirectory(Path.Combine(_repo, "src"));
        File.WriteAllText(Cited, RecordedChange.WorkingText);
        _outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
        File.WriteAllText(Path.Combine(_outside, "f.cs"), OutsideText);
        _git = RecordedChange.Git(Path.Combine(_root, "scratch"));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Cited => Path.Combine(_repo, "src", "f.cs");

    private string DotGit => Path.Combine(_repo, ".git");

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private void RefusedUnread(SourceChange change, string problem)
    {
        Assert.StartsWith(problem, change.Problem, StringComparison.Ordinal);
        Assert.Empty(change.Commits);
        Assert.DoesNotContain("OUTSIDE-SECRET", JsonSerializer.Serialize(change), StringComparison.Ordinal);
        Assert.Empty(_git.Asked);
    }

    /// <summary>Moves a folder of <c>.git</c> away and leaves a link to it in its place.</summary>
    private void Relink(string path)
    {
        var moved = Path.Combine(_root, "moved");
        Directory.Move(path, moved);
        TestLinks.Junction(path, moved);
    }

    [Theory]
    [InlineData("", "has a .git that is a link or junction")]
    [InlineData("objects", "has .git/objects as a link or junction")]
    [InlineData("refs", "has .git/refs as a link or junction")]
    [InlineData("objects/pack", "has .git/objects/pack as a link or junction")]
    [InlineData("objects/ab", "has a link or junction in .git/objects (ab)")]
    public async Task ChangesSince_GitFolderIsAJunction_Refused(string folder, string problem)
    {
        Relink(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(DotGit, folder))));

        var change = await new SourceHistory(_git).ChangesSinceAsync(Cited, Since, [_repo], [], Ct);

        RefusedUnread(change, $"the repository {_repo} {problem}");
    }

    [Theory]
    [InlineData("shallow")]
    [InlineData("packed-refs")]
    [InlineData("HEAD")]
    public async Task ChangesSince_GitFileWithASecondName_Refused(string name)
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("the link count is checked on Windows");
        File.Delete(Path.Combine(DotGit, name));
        TestLinks.HardLink(Path.Combine(DotGit, name), Path.Combine(_outside, "f.cs"));

        var change = await new SourceHistory(_git).ChangesSinceAsync(Cited, Since, [_repo], [], Ct);

        RefusedUnread(change, $"the repository {_repo} has a .git/{name} that is a link or has another name");
    }

    // a file whose objects or refs lie in another directory
    [Theory]
    [InlineData("objects/info/alternates", "borrows the objects of other directories")]
    [InlineData("commondir", "shares another directory's refs")]
    public async Task ChangesSince_GitFileNamingAnotherDirectory_Refused(string file, string problem)
    {
        await File.WriteAllTextAsync(Path.Combine(DotGit, file), "C:/other/.git/objects\n", Ct);

        var change = await new SourceHistory(_git).ChangesSinceAsync(Cited, Since, [_repo], [], Ct);

        RefusedUnread(change, $"the repository {_repo} {problem}");
    }

    /// <summary>The configured repository path is a junction, or a folder above it is.</summary>
    [Fact]
    public async Task ChangesSince_RootThroughALink_Refused_AtItsOwnPathRead()
    {
        var linkedRoot = Path.Combine(_root, "linked-repo");
        TestLinks.Junction(linkedRoot, _repo);
        var linkedAbove = Path.Combine(_root, "linked-above");
        TestLinks.Junction(linkedAbove, Path.Combine(_root, "above"));
        var history = new SourceHistory(_git);

        foreach (var root in new[] { linkedRoot, Path.Combine(linkedAbove, "repo") })
        {
            Assert.True(File.Exists(Path.Combine(root, ".git", "HEAD"))); // control: the path leads to the repository
            var change = await history.ChangesSinceAsync(Path.Combine(root, "src", "f.cs"), Since, [root], [], Ct);
            Assert.EndsWith("the hub reads a repository only at its configured path", change.Problem,
                StringComparison.Ordinal);
        }

        Assert.Empty(_git.Asked);
        Assert.Null((await history.ChangesSinceAsync(Cited, Since, [_repo], [], Ct)).Problem);
    }

    [Fact]
    public async Task ChangesSince_FolderOnTheWayIsAJunction_Refused()
    {
        TempDirs.DeleteTree(Path.Combine(_repo, "src"));
        TestLinks.Junction(Path.Combine(_repo, "src"), _outside);
        Assert.Equal(OutsideText, await File.ReadAllTextAsync(Cited, Ct)); // control: the path leads outside

        var change = await new SourceHistory(_git).ChangesSinceAsync(Cited, Since, [_repo], [], Ct);

        RefusedUnread(change, Refused);
    }

    /// <summary>A folder swapped for a junction after the path check.</summary>
    [Fact]
    public async Task ChangesSince_FolderSwappedForAJunctionBeforeTheOpen_Refused()
    {
        var history = new SourceHistory(_git)
        {
            BeforeOpen = () =>
            {
                TempDirs.DeleteTree(Path.Combine(_repo, "src"));
                TestLinks.Junction(Path.Combine(_repo, "src"), _outside);
                return Task.CompletedTask;
            }
        };

        var change = await history.ChangesSinceAsync(Cited, Since, [_repo], [], Ct);

        Assert.Equal(OutsideText, await File.ReadAllTextAsync(Cited, Ct)); // control: the path leads outside now
        RefusedUnread(change, Refused);
    }

    /// <summary>A hard-linked working file may be a file outside.</summary>
    [Fact]
    public async Task ChangesSince_WorkingFileWithASecondName_Refused()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("the link count is checked on Windows");
        File.Delete(Cited);
        TestLinks.HardLink(Cited, Path.Combine(_outside, "f.cs"));
        Assert.Equal(OutsideText, await File.ReadAllTextAsync(Cited, Ct)); // control: the name inside reads the file outside

        var change = await new SourceHistory(_git).ChangesSinceAsync(Cited, Since, [_repo], [], Ct);

        RefusedUnread(change, Refused);
    }

    /// <summary>A file swapped for a link after the walk: the target, locked here, is never opened.</summary>
    [Fact]
    public async Task ChangesSince_WorkingFileSwappedForALink_Refused_TargetNeverOpened()
    {
        var target = Path.Combine(_outside, "f.cs");
        try
        {
            File.CreateSymbolicLink(Path.Combine(_root, "link-probe"), target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"this account cannot make file links here: {ex.Message}");
        }

        using var locked = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var history = new SourceHistory(_git)
        {
            BeforeOpen = () =>
            {
                File.Delete(Cited);
                File.CreateSymbolicLink(Cited, target);
                return Task.CompletedTask;
            }
        };

        var change = await history.ChangesSinceAsync(Cited, Since, [_repo], [], Ct);

        RefusedUnread(change, Refused);
    }

    /// <summary>On Windows the repository and .git folders are held open for the call: no rename while it runs.</summary>
    [Fact]
    public async Task ChangesSince_RepositoryFolders_HeldForTheCall()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("a folder held open blocks a rename on Windows only");
        var blocked = new List<string>();
        var history = new SourceHistory(_git)
        {
            BeforeOpen = () =>
            {
                foreach (var folder in new[]
                         {
                             Path.Combine(_root, "above"), _repo, DotGit, Path.Combine(DotGit, "objects"),
                             Path.Combine(DotGit, "objects", "pack"), Path.Combine(DotGit, "refs")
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

        var change = await history.ChangesSinceAsync(Cited, Since, [_repo], [], Ct);

        Assert.Null(change.Problem);
        Assert.Equal(["above", "repo", ".git", "objects", "pack", "refs"], blocked);
        Directory.Move(_repo, _repo + "-moved"); // control: nothing is held after the call
    }
}
