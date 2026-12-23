using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes.Grants;
using AgentsHub.Install.Tests.Fakes.Uninstall;
using static AgentsHub.Install.Tests.Fakes.Uninstall.UninstallWorld;

namespace AgentsHub.Install.Tests;

/// <summary>Which directory <c>--remove-data</c> refuses to delete, before anything is changed.</summary>
public sealed class UninstallDataDirTests
{
    private const string Project = @"D:\work\project";

    [Fact]
    public async Task RemoveData_ProjectWithBinAndData_Refused()
    {
        var w = Installed();
        w.Fake.Files.AddFile(Project + @"\bin\tool.exe", [1]);
        w.Fake.Files.AddFile(Project + @"\data\notes.txt", [1]);

        await RefusedAsync(w, Project, "does not hold the installer's layout");
    }

    [Theory]
    [InlineData(@"D:\", "is a drive root")]
    [InlineData(GrantWorld.Profile, @"is or contains C:\Users\owner")]
    [InlineData(@"C:\Users", @"is or contains C:\Users\owner")]
    public async Task RemoveData_RootThatTheRegistrationNames_Refused(string dir, string why)
    {
        var w = Installed();
        Register(w, Path.Join(dir, "data", "hub.db"));

        await RefusedAsync(w, dir, why);
    }

    [Fact]
    public async Task RemoveData_AnotherNameOfAProfile_Refused()
    {
        const string shortName = @"C:\Users\OWNER~1";
        var w = Installed();
        Register(w, shortName + @"\data\hub.db");
        w.Fake.Links.SetFinalPath(shortName, @"\\?\" + GrantWorld.Profile);

        await RefusedAsync(w, shortName, @"is or contains C:\Users\owner");
    }

    [Fact]
    public async Task RemoveData_Link_Refused()
    {
        var w = Installed();
        w.Grants.Junction(DataDir, @"D:\hub");

        await RefusedAsync(w, DataDir, "is a link");
    }

    /// <summary>The first run took the registration, the log and the database: nothing marks what a held file left.</summary>
    [Fact]
    public async Task RemoveData_AgainAfterAHalfFinishedRemoval_SaysToDeleteItByHand()
    {
        var w = Installed();
        w.Fake.Files.DeleteTree(DataDir);
        w.Fake.Files.AddFile(Image, [1]);
        Unregister(w);

        await RefusedAsync(w, DataDir, "if an earlier uninstall left it, delete it by hand");
    }

    [Fact]
    public async Task RemoveData_AfterARunWithoutIt_TheDatabaseMarksTheDirectory()
    {
        var w = Installed();
        await w.RunAsync(Options(apply: true));
        Unregister(w);

        var run = await w.RunAsync(Options(removeData: true, apply: true));

        Assert.True(run.Exit == VerbRun.Clean, string.Join(" | ", run.Lines));
        Assert.Null(w.Fake.Files.Stat(DataDir));
    }

    private static void Register(UninstallWorld w, string database)
    {
        w.Fake.Registry.Set(RegisteredService.Key, "Environment", new[] { $"Hub__DataPath={database}" });
        w.Fake.Files.AddFile(database, [1]);
    }

    private static void Unregister(UninstallWorld w)
    {
        w.Fake.Registry.Set(RegisteredService.Key, "Environment", Array.Empty<string>());
    }

    private static async Task RefusedAsync(UninstallWorld w, string dir, string why)
    {
        var run = await w.RunAsync(Options(removeData: true, apply: true) with { DataDir = dir });

        Assert.True(run.Exit == VerbRun.Blocked, string.Join(" | ", run.Lines));
        Assert.Contains(why, Assert.Single(run.Lines), StringComparison.Ordinal);
        Assert.Empty(w.RunWrites);
    }
}
