using System.Globalization;
using System.Text;
using AgentsHub.Cli.Verbs.Installer;
using AgentsHub.Install.FirstInstall;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes;

namespace AgentsHub.Cli.Tests;

public sealed partial class InstallRunTests
{
    private const string Journal = @"C:\ProgramData\AgentsHub\install\first-install.json";
    private const string LockPath = @"C:\ProgramData\AgentsHub.install.lock";
    private const string Repo = @"C:\work\hub";
    private const string Image = @"C:\ProgramData\AgentsHub\bin\v1\AgentsHub.Core.exe";
    private static readonly DateTimeOffset OtherStarted = new(2026, 12, 21, 11, 0, 0, TimeSpan.Zero);

    private readonly Dictionary<string, string?> _environment = new(StringComparer.Ordinal)
    {
        ["ProgramData"] = @"C:\ProgramData", ["USERPROFILE"] = @"C:\Users\owner", ["LOCALAPPDATA"] = @"C:\Users\owner\AppData\Local",
        ["SystemRoot"] = @"C:\Windows", ["ProgramFiles"] = @"C:\Program Files", ["ProgramFiles(x86)"] = @"C:\Program Files (x86)", ["PATH"] = "",
    };

    private readonly FakeMachine _fake = new();

    public InstallRunTests()
    {
        _fake.Files.AddDirectory(@"C:\ProgramData");
        _fake.Processes.Add(new ProcessFacts(_fake.Processes.Self.Id, FakeMachine.Start.AddMinutes(-1), _fake.Processes.Self.ImagePath));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunAsync_DryRunWithAJournalLeft_Exit2NothingPlanned()
    {
        _fake.Files.AddFile(Journal, [1]);

        var run = await InstallRun.RunAsync(Context(), new InstallOptions { Repo = Repo }, Ct);

        Assert.Equal(2, run.Exit);
        Assert.StartsWith($"blocked: a first install was cut and left its journal {Journal}", Assert.Single(run.Lines), StringComparison.Ordinal);
        Assert.Empty(_fake.Processes.Requests);
    }

    [Fact]
    public async Task RunAsync_ApplyWithACutJournal_UndoneBeforeThePlan()
    {
        CutJournal();

        var run = await InstallRun.RunAsync(Context(), new InstallOptions { Repo = Repo, Apply = true }, Ct);

        Assert.True(run.Exit == 1, string.Join(" | ", run.Lines));
        Assert.StartsWith("a first install was cut", run.Lines[0], StringComparison.Ordinal);
        Assert.Equal("run the install again", run.Lines[^1]);
        Assert.Empty(_fake.Processes.Requests);
    }

    [Fact]
    public async Task RunAsync_ApplyWhileAnotherRunHoldsTheLock_Exit2JournalKept()
    {
        CutJournal();
        HeldByAnotherRun();
        var before = _fake.Log.Writes.Count;

        var run = await InstallRun.RunAsync(Context(), new InstallOptions { Repo = Repo, Apply = true }, Ct);

        Assert.Equal(2, run.Exit);
        Assert.StartsWith($"blocked: another run holds {LockPath} (process 200", Assert.Single(run.Lines), StringComparison.Ordinal);
        Assert.NotNull(_fake.Files.Stat(Journal));
        Assert.Equal(before, _fake.Log.Writes.Count(w => !w.StartsWith("file create-new ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task RunAsync_ApplyOnAnUpgradeWhileTheLockIsHeld_Exit2NothingRead()
    {
        Registered("Hub__DataPath=C:\\ProgramData\\AgentsHub\\data\\hub.db");
        HeldByAnotherRun();

        var run = await InstallRun.RunAsync(Context(), new InstallOptions { Repo = Repo, Apply = true }, Ct);

        Assert.Equal(2, run.Exit);
        Assert.Contains("another run holds", Assert.Single(run.Lines), StringComparison.Ordinal);
        Assert.Empty(_fake.Processes.Requests);
    }

    [Fact]
    public async Task RunAsync_ApplyThatThrows_ReleasesTheLock()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => InstallRun.RunAsync(Context(), new InstallOptions { Repo = Repo, Apply = true }, Ct));

        Assert.Contains($"file create-new {LockPath}", _fake.Log.Writes, StringComparer.Ordinal);
        Assert.Null(_fake.Files.Stat(LockPath));
    }

    [Fact]
    public async Task FlipVerbs_NoService_Exit2NothingWritten()
    {
        var run = await FlipRuns.GrantAsync(Context(), @"C:\mem", true, Ct);

        Assert.Equal(2, run.Exit);
        Assert.Contains("is not installed", Assert.Single(run.Lines), StringComparison.Ordinal);
        Assert.Empty(_fake.Log.Writes);
    }

    [Fact]
    public async Task FlipVerbs_NoAccount_Exit2NothingWritten()
    {
        Registered("Hub__DataPath=C:\\ProgramData\\AgentsHub\\data\\hub.db");

        var run = await FlipRuns.RevokeAsync(Context(), @"C:\mem", true, Ct);

        Assert.Equal(2, run.Exit);
        Assert.StartsWith("blocked: the account aghub of service AgentsHub does not exist", Assert.Single(run.Lines), StringComparison.Ordinal);
        Assert.Empty(_fake.Log.Writes);
    }

    [Fact]
    public async Task Uninstall_DatabaseRegisteredOutsideADataFolder_Exit2PassDataDirNothingDeleted()
    {
        Registered(@"Hub__DataPath=C:\Hub\hub.db");
        _fake.Files.AddFile(@"C:\Hub\hub.db", [1]);

        var run = await ServiceRuns.UninstallAsync(Context(), new InstallOptions { RemoveData = true, Apply = true }, Ct);

        Assert.Equal(2, run.Exit);
        Assert.Contains("pass --data-dir", Assert.Single(run.Lines), StringComparison.Ordinal);
        Assert.Empty(_fake.Log.Writes);
        Assert.NotNull(_fake.Files.Stat(@"C:\Hub\hub.db"));
    }

    [Fact]
    public async Task Uninstall_PathCannotBeCleanedDataDirNotTheDefault_RemainsNamesDataDir()
    {
        Registered(@"Hub__DataPath=D:\Agents Hub\data\hub.db");
        _fake.Registry.Set(MachineEnvironment.Key, "Path", 7);

        var run = await ServiceRuns.UninstallAsync(Context(), new InstallOptions { Apply = true }, Ct);

        Assert.Equal(1, run.Exit);
        Assert.Contains("--data-dir \"D:\\Agents Hub\"", Assert.Single(run.Lines, l => l.StartsWith("REMAINS: ", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    private InstallContext Context()
    {
        var host = new CliHost(TextWriter.Null, TextWriter.Null, name =>
            {
                _asked.Add(name);
                return _environment.GetValueOrDefault(name);
            }, Repo,
            () => throw new InvalidOperationException("an install verb never calls the hub"));
        return InstallContext.Of(_fake.Machine, host);
    }

    private void Registered(string dataPath)
    {
        _fake.Services.Set(new ServiceFacts(RegisteredService.Name, ServiceState.Running, ServiceStartMode.Automatic, true, Image, @".\aghub", 3000));
        _fake.Registry.Set(RegisteredService.Key, "Environment", new[] { dataPath, "Hub__PipeName=agents-hub" });
    }

    private void CutJournal()
    {
        AccessEntry[] closed =
        [
            new(WellKnownSids.LocalSystem, AceKind.Allow, 0x1F01FF, AceInheritance.ObjectInherit | AceInheritance.ContainerInherit),
            new(WellKnownSids.Administrators, AceKind.Allow, 0x1F01FF, AceInheritance.ObjectInherit | AceInheritance.ContainerInherit),
        ];
        foreach (var path in new[] { Path.GetDirectoryName(Journal)!, Journal })
            _fake.AccessControl.Set(path, new SecurityFacts(WellKnownSids.Administrators, true, closed, "O:BA"));
        FirstInstallJournal.Begin(_fake.Files, _fake.AccessControl, Journal);
    }

    private void HeldByAnotherRun()
    {
        _fake.Processes.Add(new ProcessFacts(200, OtherStarted, @"C:\x\aghub.exe"), staysAlive: true);
        _fake.Files.AddFile(LockPath, Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"{{\"pid\":200,\"started\":\"{OtherStarted.UtcDateTime:o}\"}}")));
    }
}
