using AgentsHub.Cli.Verbs.Installer;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.Package;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>Where a run takes its build from: --repo, the package around this aghub, a checkout; and a package that does not hold.</summary>
public sealed partial class InstallRunTests : IDisposable
{
    private const string Installed = @"C:\ProgramData\AgentsHub\bin\1.4.0";
    private const string Clone = @"C:\clone";

    private static readonly string[] BuildVariables = ["PATH", "PATHEXT"];

    private readonly List<string> _asked = [];
    private readonly string _tools = Directory.CreateTempSubdirectory("aghub-tools-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_tools);
    }

    [Fact]
    public async Task Install_FromPackage_NoBuildToolAskedFor()
    {
        RunFrom(FakePackage.Extract(_fake));
        FakePackage.AddRuntimes(_fake);

        var run = await InstallRun.RunAsync(Context(), new InstallOptions(), Ct);

        Assert.True(run.Exit == 0, string.Join('\n', run.Lines));
        Assert.Contains($"[1 preflight] service AgentsHub is not installed: a first install of 1.4.0 from the package {FakePackage.Root}", run.Lines, StringComparer.Ordinal);
        Assert.DoesNotContain(run.Lines, l => l.Contains("pnpm", StringComparison.Ordinal));
        // an aghub on PATH, if any, is another one: the line names the program that was started
        Assert.Equal($@"dry run: nothing was changed. Apply: {FakePackage.Root}\cli\aghub.exe install --apply", run.Lines[^1]);
        Assert.Empty(_fake.Processes.Requests);
        Assert.Empty(_asked.Intersect(BuildVariables, StringComparer.Ordinal));
        Assert.DoesNotContain(_fake.Log.Calls, c => c.Contains("vswhere.exe", StringComparison.Ordinal));
        Assert.Empty(_fake.Log.Writes);
    }

    [Theory]
    [InlineData("changed", false)]
    [InlineData("changed", true)]
    [InlineData("missing", true)]
    [InlineData("manifest", true)]
    public async Task Install_PackageDamaged_Exit2NamesFileNothingChanged(string damage, bool apply)
    {
        RunFrom(FakePackage.Extract(_fake));
        FakePackage.AddRuntimes(_fake);
        var file = $@"{FakePackage.Root}\{(string.Equals(damage, "manifest", StringComparison.Ordinal) ? "package.json" : @"wwwroot\index.html")}";
        var size = _fake.Files.Read(file).Length;
        _fake.Files.Delete(file);
        if (!string.Equals(damage, "missing", StringComparison.Ordinal))
            _fake.Files.AddFile(file, new byte[size]);
        var before = _fake.Log.Writes.Count;

        var run = await InstallRun.RunAsync(Context(), new InstallOptions { Apply = apply }, Ct);

        Assert.Equal(2, run.Exit);
        Assert.StartsWith($"blocked: {file} ", Assert.Single(run.Lines), StringComparison.Ordinal);
        Assert.DoesNotContain(_fake.Log.Writes.Skip(before), w => !w.Contains(LockPath, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Install_FromPackageRuntimeMissing_Exit2NamesRuntime(bool apply)
    {
        RunFrom(FakePackage.Extract(_fake));
        _fake.Files.AddDirectory(FakePackage.Dotnet + @"\shared\Microsoft.NETCore.App\11.0.1");
        // the user's own variable is not the service's
        _environment["DOTNET_ROOT"] = @"D:\dotnet";
        FakePackage.AddRuntimes(_fake, @"D:\dotnet");

        var run = await InstallRun.RunAsync(Context(), new InstallOptions { Apply = apply }, Ct);

        Assert.Equal(2, run.Exit);
        var line = Assert.Single(run.Lines);
        Assert.StartsWith($"blocked: no Microsoft.AspNetCore.App 11 in {FakePackage.Dotnet}", line, StringComparison.Ordinal);
        Assert.Contains("winget install Microsoft.DotNet.Runtime.11 Microsoft.DotNet.AspNetCore.11", line, StringComparison.Ordinal);
        Assert.DoesNotContain(_fake.Log.Writes, w => !w.Contains(LockPath, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Install_SettingsRunOfInstalledPackage_NeedsNoCheckout()
    {
        InstalledFromAPackage();
        _fake.Files.AddFile(@"C:\cfg\hub.json", """{ "Extra": { "Setting": "x" } }"""u8.ToArray());

        var run = await InstallRun.RunAsync(Context(), new InstallOptions { ConfigFile = @"C:\cfg\hub.json" }, Ct);

        Assert.True(run.Exit == 0, string.Join('\n', run.Lines));
        Assert.Contains($"[1 preflight] to install: 1.4.0 from the package {Installed} - the installed version: its files are copied again", run.Lines, StringComparer.Ordinal);
        Assert.Contains("[5 config] setting: Extra__Setting=x", run.Lines, StringComparer.Ordinal);
        // the installed aghub is the one on PATH
        Assert.Equal("dry run: nothing was changed. Apply: aghub install --apply", run.Lines[^1]);
        Assert.Empty(_fake.Processes.Requests);
    }

    [Fact]
    public async Task Install_SwitchesRunOfInstalledPackage_NeedsNoCheckout()
    {
        InstalledFromAPackage();

        var run = await InstallRun.RunAsync(Context(), new InstallOptions { Enable = ["Graph"] }, Ct);

        Assert.True(run.Exit == 0, string.Join('\n', run.Lines));
        Assert.Contains(run.Lines, l => l.StartsWith("[1 preflight] mode: switches only - no build; the installed version 1.4.0", StringComparison.Ordinal));
        Assert.Empty(_fake.Processes.Requests);
    }

    [Fact]
    public async Task Install_NewerPackageOverAnInstalledHub_PlannedAsAnUpgradeFromIt()
    {
        const string newer = @"C:\my files\agents-hub-1.5.0-win-x64";
        InstalledFromAPackage();
        RunFrom(FakePackage.Extract(_fake, newer, "1.5.0"));

        var run = await InstallRun.RunAsync(Context(), new InstallOptions(), Ct);

        Assert.True(run.Exit == 0, string.Join('\n', run.Lines));
        Assert.Contains($"[1 preflight] to install: 1.5.0 from the package {newer}", run.Lines, StringComparer.Ordinal);
        Assert.Contains(run.Lines, l => l.Contains(@"would publish into C:\ProgramData\AgentsHub\bin\1.5.0 while the service runs 1.4.0", StringComparison.Ordinal));
        Assert.Equal($"dry run: nothing was changed. Apply: & \"{newer}\\cli\\aghub.exe\" install --apply", run.Lines[^1]);
    }

    [Fact]
    public async Task Install_AnotherVersionAskedOfAPackage_Exit2()
    {
        RunFrom(FakePackage.Extract(_fake));
        FakePackage.AddRuntimes(_fake);

        var run = await InstallRun.RunAsync(Context(), new InstallOptions { Version = "2.0.0" }, Ct);

        Assert.Equal(2, run.Exit);
        Assert.StartsWith("blocked: --version 2.0.0", Assert.Single(run.Lines), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Install_NoSourceAnywhere_Exit2()
    {
        var run = await InstallRun.RunAsync(Context(), new InstallOptions(), Ct);

        Assert.Equal(2, run.Exit);
        Assert.StartsWith("blocked: no build to install", Assert.Single(run.Lines), StringComparison.Ordinal);
    }

    /// <summary>A package extracted inside a clone, started in the directory of another clone.</summary>
    [Theory]
    [InlineData(true, true, true, @"C:\given")]
    [InlineData(false, true, true, "the package " + Clone + @"\out")]
    [InlineData(false, false, true, Clone)]
    [InlineData(false, false, false, Repo)]
    public async Task Install_SourceOrder_RepoThenPackageThenCheckout(bool repo, bool package, bool aboveExe, string from)
    {
        RunFrom(FakePackage.Extract(_fake, Clone + @"\out"));
        FakePackage.AddRuntimes(_fake);
        if (!package)
            _fake.Files.Delete(Clone + @"\out\package.json");
        if (aboveExe)
            _fake.Files.AddFile(Clone + @"\AgentsHub.slnx", [1]);
        _fake.Files.AddFile(Repo + @"\AgentsHub.slnx", [1]);
        BuildTools();

        var run = await InstallRun.RunAsync(Context(), new InstallOptions { Repo = repo ? @"C:\given" : null }, Ct);

        Assert.True(run.Exit == 0, string.Join('\n', run.Lines));
        Assert.EndsWith($" from {from}", Assert.Single(run.Lines, l => l.Contains("a first install of", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Package_CheckoutWithChanges_Exit2NothingWritten()
    {
        _fake.Files.AddFile(Repo + @"\AgentsHub.slnx", [1]);
        BuildTools(" M README.md\n");

        var run = await PackageRun.RunAsync(Context(), "1.4.0", "out", Ct);

        Assert.Equal(2, run.Exit);
        Assert.StartsWith("blocked: 1 uncommitted change(s)", Assert.Single(run.Lines), StringComparison.Ordinal);
        Assert.DoesNotContain(_fake.Log.Writes, w => !w.StartsWith("process run", StringComparison.Ordinal));
    }

    /// <summary>What the build makes: PackageTests; here it gets as far as the missing linker.</summary>
    [Fact]
    public async Task Package_CleanCheckout_BuiltBelowTheCurrentDirectory()
    {
        _fake.Files.AddFile(Repo + @"\AgentsHub.slnx", [1]);
        BuildTools();

        var run = await PackageRun.RunAsync(Context(), "1.4.0", "out", Ct);

        Assert.Equal(1, run.Exit);
        Assert.StartsWith("FAILED step 'publish': vswhere.exe not found", run.Lines[^1], StringComparison.Ordinal);
        Assert.Contains($@"file create-directory {Repo}\out\agents-hub-1.4.0-win-x64", _fake.Log.Writes, StringComparer.Ordinal);
    }

    private void RunFrom(string exe)
    {
        _fake.Processes.Self = _fake.Processes.Self with { ImagePath = exe };
    }

    /// <summary>git, dotnet and pnpm as files on PATH, never started: the fake port answers for git.</summary>
    private void BuildTools(string status = "")
    {
        foreach (var tool in new[] { "git.exe", "dotnet.exe", "pnpm.exe" })
            File.WriteAllBytes(Path.Join(_tools, tool), []);
        _environment["PATH"] = _tools;
        _environment["PATHEXT"] = ".EXE";
        _fake.Processes.Respond = r => new ProcessResult(0, r.Arguments.Contains("status", StringComparer.Ordinal) ? status : "abc1234\n", "", false);
    }

    /// <summary>A running hub whose version directory is a package, and its aghub as this process.</summary>
    private void InstalledFromAPackage()
    {
        RunFrom(FakePackage.Extract(_fake, Installed));
        FakePackage.AddRuntimes(_fake);
        _fake.Services.Set(new ServiceFacts(RegisteredService.Name, ServiceState.Running, ServiceStartMode.Automatic, true, Installed + @"\AgentsHub.Core.exe", @".\aghub", 3000));
        _fake.Registry.Set(RegisteredService.Key, "Start", 2);
        _fake.Registry.Set(RegisteredService.Key, "DelayedAutostart", 1);
        _fake.Registry.Set(RegisteredService.Key, "Environment", new[]
        {
            @"Hub__DataPath=C:\ProgramData\AgentsHub\data\hub.db", @"Hub__BackupDir=D:\backup", "Hub__PipeName=agents-hub",
            $"Hub__OwnerSid={_fake.Processes.Self.UserSid}",
        });
        _fake.Accounts.Add(new LocalAccount("aghub", FakeAccounts.MachineDomain + "-1100", "Agents Hub service account", true, false));
        _fake.Files.AddFile(@"C:\ProgramData\AgentsHub\data\hub.db", new byte[64]);
        _fake.Files.AddDirectory(@"D:\backup");
        _fake.AccessControl.Set(@"C:\ProgramData\AgentsHub\bin", new SecurityFacts(WellKnownSids.Administrators, true, [], "O:BA"));
    }
}
