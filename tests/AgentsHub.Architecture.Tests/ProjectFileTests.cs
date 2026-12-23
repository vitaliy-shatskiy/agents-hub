using System.Xml.Linq;

namespace AgentsHub.Architecture.Tests;

public sealed class ProjectFileTests
{
    private static readonly string Root = RepoRoot.Find();

    private static IEnumerable<string> SrcProjects()
    {
        return Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.csproj", SearchOption.AllDirectories);
    }

    [Fact]
    public void SrcProjects_EachOne_HasADeclaredRow()
    {
        var onDisk = SrcProjects().Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal);

        Assert.Equal(DeclaredDependencies.Rows.Select(r => r.Project).Order(StringComparer.Ordinal), onDisk);
    }

    [Fact]
    public void SrcProjects_ProjectReferences_NeverPointOutsideSrc()
    {
        var src = Path.Combine(Root, "src") + Path.DirectorySeparatorChar;

        var outside = SrcProjects()
            .SelectMany(p => XDocument.Load(p).Descendants("ProjectReference")
                .Select(r => (Project: Path.GetFileName(p),
                    Target: Path.GetFullPath(Path.Combine(Path.GetDirectoryName(p)!, (string?)r.Attribute("Include") ?? "")))))
            .Where(r => !r.Target.StartsWith(src, StringComparison.OrdinalIgnoreCase))
            .Select(r => $"{r.Project} -> {Path.GetRelativePath(Root, r.Target)}");

        Assert.Empty(outside);
    }
}
