using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     The catalog over a listing (<see cref="IRepoFiles" />, git's view): a failed or wrongly empty listing falls back to
///     the walk with a problem said, never an empty repository.
/// </summary>
public sealed class ProjectCatalogListingTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-catalog-listing-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private string Write(string relative)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "# script\n");
        return path;
    }

    private RepoFacts Read(IRepoFiles? listing)
    {
        return ProjectCatalog.Read(new ProjectOptions([_root], InstallScript: "install.ps1"), listing)
            .For(_root);
    }

    private List<string> Scripts(RepoFacts facts)
    {
        return
        [
            .. facts.Scripts.Keys.Select(k => k[(HarnessText.Norm(_root).TrimEnd('/').Length + 1)..])
                .Order(StringComparer.Ordinal)
        ];
    }

    [Fact]
    public void Read_Listing_ReadsTheListedFilesOnly()
    {
        var kept = Write("a.ps1");
        Write("ignored/big.ps1");
        var listing = new FakeListing(_ => [kept]);

        var facts = Read(listing);

        Assert.Equal(["a.ps1"], Scripts(facts));
        Assert.Equal([Path.GetFullPath(_root)], listing.Asked);
        Assert.Empty(facts.Problems);
    }

    [Fact]
    public void Read_ListingNamesAGoneFileOrASkippedFolder_DropsThem()
    {
        var kept = Write("a.ps1");
        var skipped = Write("bin/b.ps1");
        Write("c.ps1");

        var facts = Read(new FakeListing(_ => [kept, skipped, Path.Combine(_root, "deleted.ps1")]));

        Assert.Equal(["a.ps1"], Scripts(facts));
        Assert.Empty(facts.Problems);
    }

    // git lists the files behind a junction as the tree's own; the seam is the file system's answer about the link
    [Fact]
    [Trait("Category", "Integration")]
    public void Read_ListingNamesAFileBehindALink_DropsIt()
    {
        var kept = Write("repo/a.ps1");
        Write("outside/linked.ps1");
        var root = Path.Combine(_root, "repo");
        TestLinks.Junction(Path.Combine(root, "linked"), Path.Combine(_root, "outside"));

        var facts = ProjectCatalog.Read(new ProjectOptions([root], InstallScript: "install.ps1"),
            new FakeListing(_ => [kept, Path.Combine(root, "linked", "linked.ps1")])).For(root);

        Assert.Equal([HarnessText.Norm(kept)], facts.Scripts.Keys);
        Assert.Empty(facts.Problems);
    }

    [Fact]
    public void Read_ListingFails_WalksAndSaysSo()
    {
        Write("a.ps1");
        Write("b.ps1");

        var facts = Read(new FakeListing(_ => throw new InvalidOperationException("git ls-files exited 1")));

        Assert.Equal(["a.ps1", "b.ps1"], Scripts(facts));
        var problem = Assert.Single(facts.Problems);
        Assert.Contains("git ls-files exited 1", problem, StringComparison.Ordinal);
        Assert.Contains("walked", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_ListingEmptyForATreeWithFiles_WalksAndSaysSo()
    {
        Write("a.ps1");

        var facts = Read(new FakeListing(_ => []));

        Assert.Equal(["a.ps1"], Scripts(facts));
        Assert.Contains("walked", Assert.Single(facts.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void Read_ListingEmptyForAnEmptyTree_NoProblem()
    {
        var facts = Read(new FakeListing(_ => []));

        Assert.Empty(Scripts(facts));
        Assert.Empty(facts.Problems);
    }

    [Fact]
    public void Read_NotAWorkTree_WalksWithoutAProblem()
    {
        Write("a.ps1");
        Write("b.ps1");

        var facts = Read(new FakeListing(_ => null));

        Assert.Equal(["a.ps1", "b.ps1"], Scripts(facts));
        Assert.Empty(facts.Problems);
    }

    [Fact]
    public void Read_NoListing_Walks()
    {
        Write("a.ps1");
        Write("bin/b.ps1");

        Assert.Equal(["a.ps1"], Scripts(Read(null)));
    }

    private sealed class FakeListing(Func<string, IReadOnlyList<string>?> list) : IRepoFiles
    {
        public List<string> Asked { get; } = [];

        public RepoListing? List(string root)
        {
            Asked.Add(root);
            return list(root) is { } files ? new RepoListing(files, []) : null;
        }
    }
}
