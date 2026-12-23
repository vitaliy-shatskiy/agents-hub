using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Atlas.Tests;

public sealed class AtlasSnapshotListingTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-snapshot-listing-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private string Write(string relative)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x\n");
        return path;
    }

    /// <summary>
    ///     The tree is a harness tree (the tools root), not a repository: the project catalog, which reads repositories
    ///     through the
    ///     same listing, says nothing of it, so each problem asserted is the snapshot's own.
    /// </summary>
    private AtlasSnapshot Build(IRepoFiles? listing)
    {
        return AtlasSnapshot.Build(new AtlasSources(new AtlasOptions(
            new HarnessOptions(Path.Combine(_root, "home-not-there"), _root),
            new ProjectOptions(), 1, []), [new AllParser()], listing), CancellationToken.None);
    }

    private List<string> Read(AtlasSnapshot snapshot)
    {
        return
        [
            .. snapshot.Slots.Where(s => s.Origin == AtlasIngest.Origin(new AllParser()))
                .Select(s => s.SourcePath[(HarnessText.Norm(_root).TrimEnd('/').Length + 1)..])
                .Order(StringComparer.Ordinal)
        ];
    }

    [Fact]
    public void Build_Listing_ReadsTheListedFilesOnly()
    {
        var kept = Write("a.md");
        Write("ignored/big.md");

        var snapshot = Build(new FakeListing(_ => [kept]));

        Assert.Equal(["a.md"], Read(snapshot));
        Assert.Equal(1, snapshot.Files);
        Assert.Empty(snapshot.Problems);
    }

    [Fact]
    public void Build_ListingNamesAGoneFileOrASkippedFolder_DropsThem()
    {
        var kept = Write("a.md");
        var skipped = Write("bin/b.md");
        Write("c.md");

        var snapshot = Build(new FakeListing(_ => [kept, skipped, Path.Combine(_root, "gone.md")]));

        Assert.Equal(["a.md"], Read(snapshot));
        Assert.Empty(snapshot.Problems);
    }

    [Fact]
    public void Build_NoWorkTree_WalksAsBefore()
    {
        Write("a.md");
        Write("ignored/big.md");

        var snapshot = Build(new FakeListing(_ => null));

        Assert.Equal(["a.md", "ignored/big.md"], Read(snapshot));
        Assert.Empty(snapshot.Problems);
    }

    [Fact]
    public void Build_ListingFails_WalksWithAProblem()
    {
        Write("a.md");
        Write("ignored/big.md");

        var snapshot =
            Build(new FakeListing(_ => throw new InvalidOperationException("git ls-files exited 128: boom")));

        Assert.Equal(["a.md", "ignored/big.md"], Read(snapshot));
        Assert.Contains(snapshot.Problems,
            p => p.Contains("git ls-files exited 128: boom", StringComparison.Ordinal) &&
                 p.Contains("walked", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_EmptyListingOfATreeWithFiles_WalksWithAProblem()
    {
        Write("a.md");

        var snapshot = Build(new FakeListing(_ => []));

        Assert.Equal(["a.md"], Read(snapshot));
        Assert.Contains(snapshot.Problems, p => p.Contains("lists no file", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_ConfiguredFileTheListingOmits_StillRead()
    {
        var kept = Write("a.md");
        var settings = Write("settings.json");
        var options = new AtlasOptions(
            new HarnessOptions(Path.Combine(_root, "home-not-there"), _root, SettingsFiles: [settings]),
            new ProjectOptions(), 1, []);

        var snapshot = AtlasSnapshot.Build(new AtlasSources(options, [new AllParser()], new FakeListing(_ => [kept])),
            CancellationToken.None);

        Assert.Equal(["a.md", "settings.json"], Read(snapshot));
    }

    [Fact]
    public void Build_ListingNamesAFileTwice_OneSlot()
    {
        var kept = Write("a.md");

        var snapshot = Build(new FakeListing(_ => [kept, kept.ToUpperInvariant(), kept]));

        Assert.Single(Read(snapshot), r => string.Equals(r, "a.md", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Build_EmptyListingOfATreeWithOnlySkippedFiles_NoProblem()
    {
        Write("bin/skipped.md");

        var snapshot = Build(new FakeListing(_ => []));

        Assert.Empty(Read(snapshot));
        Assert.Empty(snapshot.Problems);
    }

    private sealed class FakeListing(Func<string, IReadOnlyList<string>?> list) : IRepoFiles
    {
        public RepoListing? List(string root)
        {
            return list(root) is { } files ? new RepoListing(files, []) : null;
        }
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
}