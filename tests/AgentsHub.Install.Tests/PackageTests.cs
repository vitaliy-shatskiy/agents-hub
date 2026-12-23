using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using AgentsHub.Install.Package;
using AgentsHub.Install.Publish;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.Package;
using AgentsHub.Install.Tests.Fakes.Publish;

namespace AgentsHub.Install.Tests;

/// <summary>A package made of a checkout: what its zip holds and what it refuses; and the read of a package's manifest.</summary>
public sealed class PackageTests
{
    private const string Out = @"D:\out";
    private const string Zip = Out + @"\agents-hub-1.4.0-win-x64.zip";
    private const string Stage = Out + @"\agents-hub-1.4.0-win-x64";

    private static readonly string[] Licences = ["LICENSE", "NOTICE", @"licenses\font.txt"];

    /// <summary>A manifest the reader must refuse, and what it says.</summary>
    private static readonly Dictionary<string, (string Json, string Says)> BadManifests = new(StringComparer.Ordinal)
    {
        ["not JSON"] = ("{", "cannot be read"),
        ["empty file"] = ("", "cannot be read"),
        ["JSON null"] = ("null", "cannot be read"),
        ["no files"] = ("""{"format":1,"version":"1.4.0","commit":"c"}""", "cannot be read"),
        ["null files"] = ("""{"format":1,"version":"1.4.0","commit":"c","files":null}""", "cannot be read"),
        ["a null file"] = ("""{"format":1,"version":"1.4.0","commit":"c","files":[null]}""", "names no file"),
        ["an empty list"] = ("""{"format":1,"version":"1.4.0","commit":"c","files":[]}""", "names no file"),
        ["another format"] = ("""{"format":2,"version":"1.4.0","commit":"c","files":[]}""", "has format 2"),
        ["a version that leaves bin"] = (Json("LICENSE", "../1.4.0"), "'../1.4.0'"),
        ["a version that is a leftover's name"] = (Json("LICENSE", "1.4.0-a.20261223101500"), "'1.4.0-a.20261223101500'"),
        ["a drive"] = (Json("C:/Windows/a.dll"), "'C:/Windows/a.dll'"),
        ["a root"] = (Json("/a.dll"), "'/a.dll'"),
        ["a parent"] = (Json("cli/../../a.dll"), "'cli/../../a.dll'"),
        ["a parent with a trailing space"] = (Json("cli/.. /a.dll"), "'cli/.. /a.dll'"),
        ["a backslash"] = (Json(@"cli\\a.dll"), @"'cli\a.dll'"),
        ["a stream"] = (Json("LICENSE:x"), "'LICENSE:x'"),
        ["itself"] = (Json("Package.json"), "'Package.json'"),
        ["one file twice"] = ($$"""{"format":1,"version":"1.4.0","commit":"c","files":[{{Row("LICENSE")}},{{Row("license")}}]}""", "'license' twice"),
    };

    private readonly FakeMachine _fake = new();

    public static TheoryData<string> BadManifestRows => [.. BadManifests.Keys];

    [Fact]
    public async Task Pack_Checkout_ZipHoldsStageManifestLicencesAndHashFile()
    {
        var run = await PackAsync();

        Assert.True(run.Exit == 0, string.Join('\n', run.Lines));
        var zip = _fake.Files.Read(Zip);
        Assert.Equal($"{Convert.ToHexStringLower(SHA256.HashData(zip))}  agents-hub-1.4.0-win-x64.zip\n", Encoding.UTF8.GetString(_fake.Files.Read(Zip + ".sha256")));
        Assert.Null(_fake.Files.Stat(Stage));

        const string extracted = @"D:\extracted";
        Unzip(zip, extracted);
        Assert.Null(StageChecks.Problem(_fake.Files, extracted));
        foreach (var licence in Licences)
            Assert.NotNull(_fake.Files.Stat(Path.Join(extracted, licence)));
        var package = FakePackage.Read(_fake, extracted);
        Assert.Equal((1, "1.4.0", FakePackage.Commit), (package.Manifest.Format, package.Manifest.Version, package.Manifest.Commit));
        // every file of the zip but the manifest itself is named
        Assert.Equal(FileTree.Files(_fake.Files, extracted).Count - 1, package.Manifest.Files.Count);
        var publishes = _fake.Processes.Requests.Where(r => string.Equals(r.FileName, FakeBuild.Dotnet, StringComparison.Ordinal)).ToList();
        Assert.Equal(DotnetPublish.Order.Count, publishes.Count);
        Assert.All(publishes, r => Assert.Contains("-p:Version=1.4.0", r.Arguments, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Pack_Pdbs_LeftOut()
    {
        var run = await PackAsync(built =>
        {
            foreach (var file in new[] { "AgentsHub.Core.pdb", @"cli\aghub.PDB" })
                Add(built, file);
        });

        Assert.True(run.Exit == 0, string.Join('\n', run.Lines));
        using var archive = new ZipArchive(new MemoryStream(_fake.Files.Read(Zip)));
        Assert.DoesNotContain(archive.Entries, e => e.FullName.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Pack_NoManagedServiceController_FailedNoZip()
    {
        var run = await PackAsync(built => _fake.Files.Delete(Path.Join(built, FakePackage.ServiceController)));

        Assert.Equal(1, run.Exit);
        Assert.Contains("System.ServiceProcess.ServiceController.dll", run.Lines[^1], StringComparison.Ordinal);
        Assert.Empty(_fake.Files.List(Out));
    }

    [Fact]
    public async Task Pack_ProgramOfAnotherVersion_FailedNoZip()
    {
        var run = await PackAsync(version: "1.4.1");

        Assert.Equal(1, run.Exit);
        Assert.Contains("reports version '1.4.0+c0ffee', not 1.4.1", run.Lines[^1], StringComparison.Ordinal);
        Assert.Empty(_fake.Files.List(Out));
    }

    [Theory]
    [InlineData("1.4")]
    [InlineData("v1.4.0")]
    [InlineData("1.4.0\n")]
    [InlineData("1.4.0-a..b")]
    [InlineData("1.4.0-a.20261223101500")]
    [InlineData(@"..\1.4.0")]
    public async Task Pack_VersionNotUsable_Exit2NothingBuilt(string version)
    {
        var run = await PackAsync(version: version);

        Assert.Equal(2, run.Exit);
        Assert.Empty(_fake.Log.Writes);
    }

    [Fact]
    public async Task Pack_ZipExists_Exit2ZipKept()
    {
        _fake.Files.AddFile(Zip, [7]);

        var run = await PackAsync();

        Assert.Equal(2, run.Exit);
        Assert.Equal([7], _fake.Files.Read(Zip));
        Assert.Empty(_fake.Log.Writes);
    }

    [Theory]
    [MemberData(nameof(BadManifestRows))]
    public void Read_ManifestNotUsable_ProblemNamesIt(string row)
    {
        var (json, says) = BadManifests[row];
        var path = Path.Join(FakePackage.Root, PackageManifest.FileName);
        _fake.Files.AddFile(path, Encoding.UTF8.GetBytes(json));

        var read = PackageReader.Read(_fake.Files, FakePackage.Root);

        Assert.Null(read.Package);
        Assert.StartsWith(path, read.Problem, StringComparison.Ordinal);
        Assert.Contains(says, read.Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PackageManifest.FileName)]
    [InlineData("LICENSE")]
    public void Read_FileCannotBeRead_ProblemNamesIt(string file)
    {
        FakePackage.Extract(_fake);
        var path = Path.Join(FakePackage.Root, file);
        _fake.Log.Fail($"file read {path}", _ => new UnauthorizedAccessException("denied"));

        var read = PackageReader.Read(_fake.Files, FakePackage.Root);

        Assert.Null(read.Package);
        Assert.Equal($"{path} cannot be read (denied)", read.Problem);
    }

    private static string Json(string path, string version = "1.4.0")
    {
        return $$"""{"format":1,"version":"{{version}}","commit":"c","files":[{{Row(path)}}]}""";
    }

    private static string Row(string path)
    {
        return $$"""{"path":"{{path}}","size":1,"sha256":"{{new string('0', 64)}}"}""";
    }

    private void Add(string root, string file)
    {
        _fake.Files.AddFile(Path.Join(root, file), Encoding.UTF8.GetBytes(file));
    }

    /// <summary>
    ///     The build of <see cref="FakeBuild" /> with the files and version resources a package needs besides;
    ///     <paramref name="also" /> gets the stage at its last publish.
    /// </summary>
    private Task<VerbRun> PackAsync(Action<string>? also = null, string version = "1.4.0")
    {
        _ = new FakeBuild(_fake);
        var build = _fake.Processes.Respond;
        _fake.Processes.Respond = request =>
        {
            var result = build(request);
            var args = request.Arguments.ToList();
            if (args.IndexOf("-o") is > 0 and var at)
                Complete(Path.GetFileNameWithoutExtension(args[1]), args[at + 1], also);
            return result;
        };
        foreach (var licence in Licences)
            Add(FakeBuild.Repo, licence);
        return new PackageBuilder(_fake.Machine).RunAsync(new PackRequest(FakeBuild.Repo, FakePackage.Commit, version, Out,
            new PublishTools(FakeBuild.Dotnet, FakeBuild.Pnpm), FakeBuild.VsInstaller, FakeBuild.SearchPath), TestContext.Current.CancellationToken);
    }

    private void Complete(string project, string output, Action<string>? also)
    {
        switch (project)
        {
            case "AgentsHub.Core":
                Add(output, FakePackage.ServiceController);
                FakePackage.RuntimeConfig(_fake, output);
                break;
            case "AgentsHub.Cli":
                Add(output, "aghub.dll");
                _fake.Files.SetProductVersion(Path.Join(output, "aghub.dll"), FakeBuild.Build);
                break;
            case "AgentsHub.HookExe":
                _fake.Files.SetProductVersion(Path.Join(output, "aghub-hook.exe"), FakeBuild.Build);
                also?.Invoke(Stage);
                break;
            default:
                break;
        }
    }

    private void Unzip(byte[] zip, string to)
    {
        using var archive = new ZipArchive(new MemoryStream(zip));
        foreach (var entry in archive.Entries)
        {
            using var content = new MemoryStream();
            using (var from = entry.Open())
                from.CopyTo(content);
            _fake.Files.AddFile(Path.Combine(to, entry.FullName.Replace('/', '\\')), content.ToArray());
        }

        foreach (var program in new[] { "AgentsHub.Core.dll", "AgentsHub.Worker.Indexer.dll" })
            _fake.Files.SetProductVersion(Path.Join(to, program), FakeBuild.Build);
    }
}
