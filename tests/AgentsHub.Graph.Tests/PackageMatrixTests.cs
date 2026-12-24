using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     The inputs of the dependency matrix: package versions, version overrides and a project's test mark. Keys print with
///     the repository as <c>R</c>.
/// </summary>
public sealed class PackageMatrixTests
{
    private static readonly string Repo =
        TextRefScan.NormalizePath(Path.Combine(AppContext.BaseDirectory, "Fixtures", "project", "repo"))!;

    private static readonly ProjectSetup Setup = Read(new ProjectSetup(OptionsFor(Repo)));

    private static readonly string[] Listed =
    [
        "src/Cafe.Cli/Cafe.Cli.csproj", "src/Cafe.Contracts/Cafe.Contracts.csproj", "src/Cafe.Core/Cafe.Core.csproj",
        "src/Cafe.Menu/Cafe.Menu.csproj", "tests/Cafe.Tests/Cafe.Tests.csproj"
    ];

    private static readonly Dictionary<string, string> RepoFiles = new(StringComparer.Ordinal)
    {
        ["Hub.slnx"] =
            "<Solution>\n<Project Path=\"src/Hub.Cli/Hub.Cli.csproj\" />\n<Project Path=\"src/Hub.Contracts/Hub.Contracts.csproj\" />\n"
            + "<Project Path=\"src/Hub.Core/Hub.Core.csproj\" />\n<Project Path=\"src/Hub.Storage/Hub.Storage.csproj\" />\n<Project Path=\"src/Hub.Ubt/Hub.Ubt.csproj\" />\n"
            + "<Project Path=\"tests/Hub.Ubt.Tests/Hub.Ubt.Tests.csproj\" />\n</Solution>\n",
        ["Directory.Packages.props"] =
            "<Project>\n  <ItemGroup>\n    <PackageVersion Include=\"System.CommandLine\" Version=\"2.0.12\" />\n"
            + "    <PackageVersion Include=\"Unused.Package\" Version=\"1.0.0\" />\n  </ItemGroup>\n</Project>\n",
        ["src/Hub.Cli/Hub.Cli.csproj"] = Csproj([@"..\Hub.Contracts\Hub.Contracts.csproj"],
            "  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n    <AssemblyName>aghub</AssemblyName>\n  </PropertyGroup>\n  <ItemGroup>\n"
            + "    <PackageReference Include=\"System.CommandLine\" />\n    <PackageReference Include=\"No.Version\" />\n  </ItemGroup>"),
        ["src/Hub.Contracts/Hub.Contracts.csproj"] =
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <Protobuf Include=\"Protos\\hub.proto\" />\n  </ItemGroup>\n</Project>\n",
        ["src/Hub.Core/Hub.Core.csproj"] = Csproj(
            [
                @"..\Hub.Contracts\Hub.Contracts.csproj", @"..\Hub.Storage\Hub.Storage.csproj",
                @"..\Hub.Ubt\Hub.Ubt.csproj"
            ],
            "  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n  </PropertyGroup>", "Microsoft.NET.Sdk.Web"),
        ["src/Hub.Storage/Hub.Storage.csproj"] = Csproj([]),
        ["src/Hub.Ubt/Hub.Ubt.csproj"] = Csproj([@"..\Hub.Storage\Hub.Storage.csproj"]),
        ["tests/Hub.Ubt.Tests/Hub.Ubt.Tests.csproj"] = Csproj([@"..\..\src\Hub.Ubt\Hub.Ubt.csproj"])
    };

    private static ProjectOptions OptionsFor(string repo)
    {
        return new ProjectOptions(
            [repo], ["tests"], "LogEntity", "log_Change", "HookRun",
            "Q", "docs/spec.md", "Decisions");
    }

    private static ProjectSetup Read(ProjectSetup setup)
    {
        _ = setup.Refresh();
        return setup;
    }

    private static ParseResult Parse(string relative, ProjectSetup? setup = null, string? repo = null)
    {
        var r = repo ?? Repo;
        var p = new CsprojParser(setup ?? Setup);
        var path = r + "/" + relative;
        Assert.True(p.Accepts(path), $"csproj accepts {path}");
        return p.Parse(new ParseInput(path, File.ReadAllText(Path.Combine(r, relative)), 1, RepoPath: r));
    }

    private static string Show(NodeRef n, string? repo = null)
    {
        return $"{n.Kind}:{n.Key.Replace(repo ?? Repo, "R", StringComparison.Ordinal)}";
    }

    private static Dictionary<string, string> AttrsOf(ParseResult r, string? repo = null)
    {
        return (r.Attrs ?? []).ToDictionary(a => Show(a.Node, repo), a => $"{AttrJson.Canonical(a.Json)} @{a.Line}",
            StringComparer.Ordinal);
    }

    [Fact]
    public void Packages_VersionFromCentralProps()
    {
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["package:Grpc.AspNetCore"] = "{\"version\":\"2.84.0\"} @3",
                ["package:Microsoft.EntityFrameworkCore.Sqlite"] = "{\"version\":\"10.0.12\"} @4"
            },
            AttrsOf(Parse("Directory.Packages.props")));
    }

    [Fact]
    public void Packages_VersionOverride_PerProject()
    {
        // Cafe.Core overrides the central EF version; Cafe.Contracts references Grpc without an override: no row for that package
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["package:Microsoft.EntityFrameworkCore.Sqlite"] =
                    "{\"overrides\":[{\"project\":\"Cafe.Core\",\"version\":\"10.0.11\"}]} @3",
                ["solution-project:R/src/Cafe.Core/Cafe.Core.csproj"] = "{\"test\":false} @1"
            },
            AttrsOf(Parse("src/Cafe.Core/Cafe.Core.csproj")));
        Assert.Equal(
            new Dictionary<string, string>
            { ["solution-project:R/src/Cafe.Contracts/Cafe.Contracts.csproj"] = "{\"test\":false} @1" },
            AttrsOf(Parse("src/Cafe.Contracts/Cafe.Contracts.csproj")));
    }

    [Fact]
    public void Projects_ReferenceCount_EqualsProjectReferences()
    {
        var results = Listed.Select(f => Parse(f)).ToList();
        var stated = Listed.Sum(f => File.ReadAllText(Path.Combine(Repo, f)).Split("<ProjectReference ").Length - 1);
        var edges = results.SelectMany(r => r.Edges).Count(e =>
            e.Kind == EdgeKinds.References && e.To.Kind is NodeKinds.SolutionProject or NodeKinds.TestProject);
        Assert.Equal(5, stated);
        Assert.Equal(stated, edges);
        // every listed project carries its test mark, the test project true
        var marks = results.SelectMany(r => AttrsOf(r)).Where(a => a.Key.Contains("project:", StringComparison.Ordinal))
            .Select(a => $"{a.Key} {a.Value}");
        Assert.Equal(
            [
                "solution-project:R/src/Cafe.Cli/Cafe.Cli.csproj {\"test\":false} @1",
                "solution-project:R/src/Cafe.Contracts/Cafe.Contracts.csproj {\"test\":false} @1",
                "solution-project:R/src/Cafe.Core/Cafe.Core.csproj {\"test\":false} @1",
                "solution-project:R/src/Cafe.Menu/Cafe.Menu.csproj {\"test\":false} @1",
                "test-project:R/tests/Cafe.Tests/Cafe.Tests.csproj {\"test\":true} @1"
            ],
            marks.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Csproj_UnlistedProject_WritesNothing()
    {
        // a project no solution lists gives no edge and no attribute row (the Indexer and the push write its slot with none)
        var r = Parse("spikes/Old/Old.csproj");
        Assert.Empty(r.Edges);
        Assert.Empty(r.Attrs ?? []);
    }

    private static string Csproj(string[] refs, string extra = "", string sdk = "Microsoft.NET.Sdk")
    {
        return
            $"<Project Sdk=\"{sdk}\">\n{extra}\n  <ItemGroup>\n{string.Join('\n', refs.Select(r => $"    <ProjectReference Include=\"{r}\" />"))}\n  </ItemGroup>\n</Project>\n";
    }

    [Fact]
    public void UsingCountsAndParsePackageVersions()
    {
        // expected package versions: System.CommandLine 2.0.12 @3, Unused.Package 1.0.0 @4
        var root = Directory.CreateTempSubdirectory("aghub-dsm-").FullName;
        try
        {
            var repo = Write(root);
            var r = Parse("Directory.Packages.props", Read(new ProjectSetup(OptionsFor(repo))), repo);
            Assert.Equal(
                [
                    "package:System.CommandLine {\"version\":\"2.0.12\"} @3",
                    "package:Unused.Package {\"version\":\"1.0.0\"} @4"
                ],
                AttrsOf(r, repo).Select(a => $"{a.Key} {a.Value}").Order(StringComparer.Ordinal));
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    [Fact]
    public void TheMatricesOfARepository_ReferenceCellsWithTheirUsingCountAndLine_LayerOrder_PackagesWithVersions()
    {
        // the references, the reference lines, the package versions and the test mark
        var root = Directory.CreateTempSubdirectory("aghub-dsm-").FullName;
        try
        {
            var repo = Write(root);
            var setup = Read(new ProjectSetup(OptionsFor(repo)));
            var projects = RepoFiles.Keys.Where(k => k.EndsWith(".csproj", StringComparison.Ordinal))
                .Select(k => Parse(k, setup, repo)).ToList();
            var edges = projects.SelectMany(p => p.Edges).Where(e => e.Kind == EdgeKinds.References).ToList();
            Assert.Equal(6, edges.Count(e => e.To.Kind is NodeKinds.SolutionProject or NodeKinds.TestProject));
            Assert.Equal(["package:No.Version", "package:System.CommandLine"],
                edges.Where(e => e.To.Kind == NodeKinds.Package).Select(e => Show(e.To, repo))
                    .Order(StringComparer.Ordinal));
            Assert.Equal(8,
                edges.Single(e =>
                    Show(e.From, repo) == "solution-project:R/src/Hub.Core/Hub.Core.csproj" &&
                    e.To.Key.EndsWith("Hub.Ubt.csproj", StringComparison.Ordinal)).Line);
            Assert.Equal(7, edges.Single(e => Show(e.To, repo) == "package:System.CommandLine").Line);
            var attrs = projects.SelectMany(p => AttrsOf(p, repo))
                .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
            Assert.Equal("{\"test\":true} @1", attrs["test-project:R/tests/Hub.Ubt.Tests/Hub.Ubt.Tests.csproj"]);
            Assert.Equal(5, attrs.Count(a => a.Value.StartsWith("{\"test\":false}", StringComparison.Ordinal)));
            Assert.DoesNotContain(attrs.Keys,
                k => k.StartsWith("package:", StringComparison.Ordinal)); // no override in the fixture
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    private static string Write(string root)
    {
        foreach (var (relative, text) in RepoFiles)
        {
            var to = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.WriteAllText(to, text);
        }

        return TextRefScan.NormalizePath(root)!;
    }
}
