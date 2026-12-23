using AgentsHub.Install.FirstInstall;
using AgentsHub.Install.Package;
using AgentsHub.Install.Publish;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.Package;
using W = AgentsHub.Install.Tests.Fakes.FirstInstall.FirstInstallWorld;

namespace AgentsHub.Install.Tests;

/// <summary>A package as the source of the publish step and of a first install, and the .NET its programs need.</summary>
public sealed class PackageInstallTests
{
    private const string Stage = @"C:\ProgramData\AgentsHub\bin\1.4.0";
    private const string ProgramFiles = @"C:\Program Files";
    private const string Environment = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
    private const string Registered = @"SOFTWARE\WOW6432Node\dotnet\Setup\InstalledVersions\x64";

    /// <summary>What the machine registers, by the case's name; the first one is the directory the service uses.</summary>
    private static readonly Dictionary<string, (string Used, (string Key, string Name, string Value)[] Values)> DotnetPlaces = new(StringComparer.Ordinal)
    {
        ["nothing registered"] = (FakePackage.Dotnet, []),
        ["registered, with a trailing backslash"] = (@"D:\dotnet", [(Registered, "InstallLocation", @"D:\dotnet\")]),
        ["DOTNET_ROOT"] = (@"E:\dotnet", [(Registered, "InstallLocation", @"D:\dotnet\"), (Environment, "DOTNET_ROOT", @"E:\dotnet")]),
        ["DOTNET_ROOT_X64 before DOTNET_ROOT"] = (@"F:\dotnet", [(Environment, "DOTNET_ROOT", @"E:\dotnet"), (Environment, "DOTNET_ROOT_X64", @"F:\dotnet")]),
        ["an empty DOTNET_ROOT"] = (FakePackage.Dotnet, [(Environment, "DOTNET_ROOT", "")]),
    };

    private readonly FakeMachine _fake = new();

    public static TheoryData<string> DotnetPlaceRows => [.. DotnetPlaces.Keys];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Copy_Package_NamedFilesAndTheManifestOnly_NoToolRun()
    {
        FakePackage.Extract(_fake);
        _fake.Files.AddFile(FakePackage.Root + @"\extra.dll", [1]);

        var outcome = await PublishAsync(FakePackage.Read(_fake));

        Assert.IsType<Published>(outcome);
        Assert.Null(_fake.Files.Stat(Stage + @"\extra.dll"));
        // the installed version is a package itself
        Assert.Equal(FakePackage.Version, FakePackage.Read(_fake, Stage).Manifest.Version);
        Assert.Empty(_fake.Processes.Requests);
        // read, never written
        Assert.DoesNotContain(_fake.Log.Writes, w => w.Contains(FakePackage.Root, StringComparison.OrdinalIgnoreCase) && !w.StartsWith("file copy ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "is not the file of the package")]
    [InlineData(true, "bytes, not the")]
    public async Task Copy_FileChangedAfterCheck_StageRemovedStepFails(bool longer, string says)
    {
        const string file = @"cli\aghub.exe";
        FakePackage.Extract(_fake);
        var package = FakePackage.Read(_fake);
        var content = _fake.Files.Read(Path.Join(FakePackage.Root, file));
        _fake.Files.AddFile(Path.Join(FakePackage.Root, file), longer ? [.. content, 1] : [.. content.Reverse()]);

        var outcome = await PublishAsync(package);

        var refused = Assert.IsType<PublishRefused>(outcome);
        Assert.StartsWith(Path.Join(Stage, file), refused.Reason, StringComparison.Ordinal);
        Assert.Contains(says, refused.Reason, StringComparison.Ordinal);
        Assert.Null(_fake.Files.Stat(Stage));
    }

    [Fact]
    public async Task Copy_ManifestChangedAfterCheck_TheBytesReadAtTheStartAreWritten()
    {
        FakePackage.Extract(_fake);
        var package = FakePackage.Read(_fake);
        var manifest = _fake.Files.Read(FakePackage.Root + @"\package.json");
        _fake.Files.AddFile(FakePackage.Root + @"\package.json", "{}"u8.ToArray());

        Assert.IsType<Published>(await PublishAsync(package));

        Assert.Equal(manifest, _fake.Files.Read(Stage + @"\package.json"));
    }

    /// <summary>The package names every file it holds, and the service still could not start from it.</summary>
    [Fact]
    public async Task Copy_PackageWithoutTheManagedServiceController_StageRemovedStepFails()
    {
        FakePackage.Extract(_fake);
        _fake.Files.Delete(Path.Join(FakePackage.Root, FakePackage.ServiceController));
        _fake.Files.AddFile(FakePackage.Root + @"\package.json",
            PackageManifest.Of(_fake.Files, FakePackage.Root, FakePackage.Version, FakePackage.Commit).ToBytes());

        var outcome = await PublishAsync(FakePackage.Read(_fake));

        Assert.StartsWith("System.ServiceProcess.ServiceController.dll is missing", Assert.IsType<PublishRefused>(outcome).Reason, StringComparison.Ordinal);
        Assert.Null(_fake.Files.Stat(Stage));
    }

    [Fact]
    public async Task Copy_DiskFails_StageRemovedAndThrows()
    {
        FakePackage.Extract(_fake);
        var package = FakePackage.Read(_fake);
        _fake.Log.Fail($@"file copy {FakePackage.Root}\LICENSE {Stage}\LICENSE", _ => new IOException("disk full"));

        await Assert.ThrowsAsync<IOException>(() => PublishAsync(package));

        Assert.Null(_fake.Files.Stat(Stage));
    }

    [Fact]
    public async Task FirstInstall_FromAPackage_InstalledWithoutBuildTools()
    {
        var world = new W();
        FakePackage.Extract(world.Fake);
        var plan = world.Plan();
        plan = plan with { Options = plan.Options with { Package = FakePackage.Read(world.Fake) } };

        var outcome = await new FirstInstaller(world.Machine).RunAsync(world.Request(plan) with { Tools = null, SearchPath = null }, Ct);

        Assert.True(outcome.Exit == 0, string.Join('\n', outcome.Lines));
        Assert.NotNull(world.Fake.Files.Stat($@"{W.DataDir}\bin\{W.Version}\package.json"));
        Assert.Empty(world.Fake.Processes.Requests);
    }

    [Theory]
    [MemberData(nameof(DotnetPlaceRows))]
    public void Runtimes_OnlyTheDirectoryTheServiceUses_Counts(string row)
    {
        var (used, values) = DotnetPlaces[row];
        FakePackage.Extract(_fake);
        foreach (var (key, name, value) in values)
            _fake.Registry.Set(key, name, value);
        foreach (var other in DotnetPlaces.Values.Select(p => p.Used).Where(d => !string.Equals(d, used, StringComparison.Ordinal)))
            FakePackage.AddRuntimes(_fake, other);
        var package = FakePackage.Read(_fake);

        var missing = PackageRuntimes.Problem(_fake.Machine, package, ProgramFiles);

        Assert.StartsWith($"no Microsoft.NETCore.App 11 and no Microsoft.AspNetCore.App 11 in {used}", missing, StringComparison.Ordinal);
        Assert.Contains("winget install Microsoft.DotNet.Runtime.11 Microsoft.DotNet.AspNetCore.11", missing, StringComparison.Ordinal);

        FakePackage.AddRuntimes(_fake, used);
        Assert.Null(PackageRuntimes.Problem(_fake.Machine, package, ProgramFiles));
    }

    [Theory]
    [InlineData("10.0.16")]
    [InlineData("12.0.0")]
    [InlineData("11.0.0-rc.2.26502.107")]
    public void Runtimes_AnotherMajorOrAPreview_Missing(string version)
    {
        FakePackage.Extract(_fake);
        FakePackage.AddRuntimes(_fake, version: version);

        Assert.NotNull(PackageRuntimes.Problem(_fake.Machine, FakePackage.Read(_fake), ProgramFiles));
    }

    [Fact]
    public void Runtimes_RuntimeConfigSaysNothing_AProblemNotAPass()
    {
        FakePackage.Extract(_fake);
        FakePackage.AddRuntimes(_fake);
        var package = FakePackage.Read(_fake);
        _fake.Files.AddFile(FakePackage.Root + @"\AgentsHub.Core.runtimeconfig.json", "{}"u8.ToArray());

        Assert.StartsWith(FakePackage.Root + @"\AgentsHub.Core.runtimeconfig.json", PackageRuntimes.Problem(_fake.Machine, package, ProgramFiles), StringComparison.Ordinal);
    }

    private Task<PublishOutcome> PublishAsync(PackageSource package)
    {
        return new HubPublisher(_fake.Machine).PublishAsync(new PublishRequest(package.Root, Stage, null, "", null, package), Ct);
    }
}
