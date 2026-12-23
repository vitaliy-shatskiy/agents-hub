using System.Runtime.Versioning;
using AgentsHub.Install.Package;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>A package read and copied on disk: a path with spaces, longer than 260 characters, its files read-only.</summary>
[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")] // real files
public sealed class PackageOnDiskTests : IDisposable
{
    private readonly WindowsFiles _files = new();
    private readonly AclFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public void ReadAndCopy_LongReadOnlyPathWithSpaces_CopyIsAPackageAndTheSourceStays()
    {
        var root = Path.Join(_folder.Under("my downloads"), new string('p', 200), new string('q', 80));
        Directory.CreateDirectory(Path.Join(root, "cli"));
        File.WriteAllText(Path.Join(root, "cli", "aghub.exe"), "cli");
        File.WriteAllText(Path.Join(root, "LICENSE"), "");
        File.WriteAllBytes(Path.Join(root, PackageManifest.FileName), PackageManifest.Of(_files, root, "1.4.0", "c0ffee").ToBytes());
        var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
        foreach (var file in before)
            File.SetAttributes(file, FileAttributes.ReadOnly);
        var stage = _folder.Dir("stage");

        Assert.Equal(root, PackageReader.RootOf(_files, Path.Join(root, "CLI", "aghub.EXE")));
        var package = PackageReader.Read(_files, root);
        Assert.Null(package.Problem);
        Assert.Null(package.Package!.CopyTo(_files, stage, TestContext.Current.CancellationToken)); // no problem: the package is there

        Assert.Equal(before.Order(StringComparer.Ordinal), Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
        Assert.Null(PackageReader.Read(_files, stage).Problem);
        Assert.Equal(File.ReadAllBytes(Path.Join(root, PackageManifest.FileName)), File.ReadAllBytes(Path.Join(stage, PackageManifest.FileName)));
    }

    [Fact]
    public void Read_FileHeldByAnotherProgram_ProblemNamesIt()
    {
        var root = _folder.Dir("package");
        var licence = Path.Join(root, "LICENSE");
        File.WriteAllText(licence, "text");
        File.WriteAllBytes(Path.Join(root, PackageManifest.FileName), PackageManifest.Of(_files, root, "1.4.0", "c0ffee").ToBytes());
        using var held = new FileStream(licence, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.StartsWith($"{licence} cannot be read (", PackageReader.Read(_files, root).Problem, StringComparison.Ordinal);
    }
}
