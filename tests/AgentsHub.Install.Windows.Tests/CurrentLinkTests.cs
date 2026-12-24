using System.Runtime.Versioning;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>The junction <c>bin\current</c> on disk: made, replaced in one step, a non-junction refused, only the link deleted.</summary>
[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")] // real junctions
public sealed class CurrentLinkTests : IDisposable
{
    private readonly AclFolder _folder = new();
    private readonly WindowsLinks _links = new();
    private readonly InstallMachine _machine = InstallMachineFactory.Create();
    private readonly string _bin;
    private readonly string _current;

    public CurrentLinkTests()
    {
        _bin = _folder.Dir("bin");
        _ = _folder.Dir(@"bin\1.0.0");
        _ = _folder.File(@"bin\1.0.0\one.txt");
        _ = _folder.Dir(@"bin\2.0.0");
        _ = _folder.File(@"bin\2.0.0\two.txt");
        _current = _folder.Under(@"bin\current");
    }

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public void Set_NoCurrent_JunctionToTheVersionMade()
    {
        Assert.Null(Set("1.0.0"));

        Assert.Equal(Path.Join(_bin, "1.0.0"), new DirectoryInfo(_current).LinkTarget);
        Assert.True(File.Exists(Path.Join(_current, "one.txt")));
        Assert.Equal(new LinkFacts(_current, LinkKind.Junction, Path.Join(_bin, "1.0.0")), _links.Read(_current));
        Assert.Equal(Path.Join(_links.FinalPath(_bin), "1.0.0"), _links.FinalPath(_current));
    }

    [Fact]
    public void Set_CurrentAndAStaleLinkThere_ReplacedAndStaleGoneTargetsKept()
    {
        Assert.Null(Set("1.0.0"));
        var stale = _folder.Junction(@"bin\current.new-stale", Path.Join(_bin, "1.0.0"));

        Assert.Null(Set("2.0.0"));

        Assert.True(File.Exists(Path.Join(_current, "two.txt")));
        Assert.False(Path.Exists(stale));
        Assert.True(File.Exists(Path.Join(_bin, "1.0.0", "one.txt")));
        Assert.Equal(["1.0.0", "2.0.0", "current"], new DirectoryInfo(_bin).EnumerateFileSystemInfos().Select(i => i.Name).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    // one step: the link is never missing, and a reader inside the old version keeps its file
    [Fact]
    public void ReplaceJunction_ReaderOpenInTheOldVersion_LinkReplaced()
    {
        Assert.Null(Set("1.0.0"));
        using var reader = File.OpenRead(Path.Join(_current, "one.txt"));

        Assert.Null(Set("2.0.0"));

        Assert.Equal(Path.Join(_bin, "2.0.0"), new DirectoryInfo(_current).LinkTarget);
        Assert.Equal('x', reader.ReadByte());
    }

    [Fact]
    public void Set_CurrentIsADirectory_RefusedAndKept()
    {
        _ = _folder.Dir(@"bin\current");
        _ = _folder.File(@"bin\current\mine.txt");

        Assert.Contains("is not a junction", Set("1.0.0"), StringComparison.Ordinal);

        Assert.True(File.Exists(Path.Join(_current, "mine.txt")));
        Assert.Null(new DirectoryInfo(_current).LinkTarget);
    }

    [Fact]
    public void Delete_JunctionThenDirectory_OnlyTheLinkGoes()
    {
        Assert.Null(Set("1.0.0"));

        _links.Delete(_current);

        Assert.False(Path.Exists(_current));
        Assert.True(File.Exists(Path.Join(_bin, "1.0.0", "one.txt")));
        _ = Assert.Throws<IOException>(() => _links.Delete(Path.Join(_bin, "1.0.0")));
        Assert.True(File.Exists(Path.Join(_bin, "1.0.0", "one.txt")));
    }

    // the uninstall deletes the bin directory with its junction in it
    [Fact]
    public void DeleteTree_JunctionInside_LinkGoesTargetKept()
    {
        var target = _folder.Tree("target");
        var dir = _folder.Tree("d");
        _ = _folder.Junction(@"d\link", target);

        new WindowsFiles().DeleteTree(dir);

        Assert.False(Path.Exists(dir));
        Assert.True(File.Exists(Path.Join(target, "sub", "b.txt")));
    }

    private string? Set(string version)
    {
        return CurrentLink.Set(_machine, _bin, version);
    }
}
