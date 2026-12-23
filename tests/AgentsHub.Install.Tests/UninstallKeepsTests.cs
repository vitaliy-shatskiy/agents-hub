using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes.Grants;
using AgentsHub.Install.Tests.Fakes.Uninstall;
using AgentsHub.Install.Uninstall;
using static AgentsHub.Install.Tests.Fakes.Uninstall.UninstallWorld;

namespace AgentsHub.Install.Tests;

/// <summary>What stays after an uninstall and how to remove it, in the <c>aghub</c> spelling, by the dry run and the run.</summary>
public sealed class UninstallKeepsTests
{
    private const string UserDir = GrantWorld.Profile + @"\AppData\Local\AgentsHub";
    private const string Stays = " stays (your own queue, hook journal, caches and project list): delete it yourself if you want it gone";
    private const string InstalledCli = Bin + @"\v1\cli\aghub.exe";

    private static readonly CommandNames Aghub = new("aghub install", "aghub install uninstall", "aghub install restart",
        "aghub install flip-revoke", "aghub install restore-access", OptionStyle.Cli);

    [Fact]
    public async Task DryRun_NoFlag_NamesBothAndTheirFlags()
    {
        var lines = await LinesAsync(Options());

        Assert.Contains($"would keep account aghub and data {DataDir}; to remove that too: add --remove-account --remove-data", lines, StringComparer.Ordinal);
        Assert.Contains(UserDir + Stays, lines, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Apply_NoFlag_NamesACommandThatStillExists()
    {
        var lines = await LinesAsync(Options(apply: true));

        // aghub is off the machine Path by then
        Assert.Contains($"to remove account aghub and data {DataDir} too: {InstalledCli} install uninstall --remove-account --remove-data --apply", lines, StringComparer.Ordinal);
        Assert.Contains(UserDir + Stays, lines, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Apply_DataDirNotTheDefault_CommandNamesIt()
    {
        var lines = await LinesAsync(Options(removeAccount: true, apply: true) with { DefaultDataDir = @"E:\other" });

        Assert.Contains($"to remove data {DataDir} too: {InstalledCli} install uninstall --data-dir \"{DataDir}\" --remove-data --apply", lines, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Apply_AccountAndUserDirectoriesNotTheDefaults_CommandNamesThem()
    {
        var options = Options(apply: true) with { Account = "hub2", QueueDir = @"D:\shared\queue", HookJournalDir = @"D:\shared\journal" };

        var lines = await LinesAsync(options, w => w.Fake.Accounts.Add(new LocalAccount("hub2", GrantWorld.Account, HubAccountDescription, true, false)));

        Assert.Contains($"to remove account hub2 and data {DataDir} too: {InstalledCli} install uninstall --account \"hub2\" " +
                        "--queue-dir \"D:\\shared\\queue\" --hook-journal-dir \"D:\\shared\\journal\" --remove-account --remove-data --apply", lines, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothFlags_OnlyTheUsersOwnFilesStay(bool apply)
    {
        var lines = await LinesAsync(Options(removeAccount: true, removeData: true, apply: apply));

        Assert.Contains(UserDir + Stays, lines, StringComparer.Ordinal);
        Assert.DoesNotContain(lines, l => l.StartsWith("would keep ", StringComparison.Ordinal) || l.StartsWith("to remove ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task QueueDirElsewhere_OnlyThatDirectoryNamed()
    {
        const string queue = @"D:\shared\queue";

        var lines = await LinesAsync(Options() with { QueueDir = queue });

        Assert.Equal([queue + Stays], lines.Where(l => l.EndsWith(Stays, StringComparison.Ordinal)), StringComparer.Ordinal);
    }

    private static async Task<IReadOnlyList<string>> LinesAsync(UninstallOptions options, Action<UninstallWorld>? arrange = null)
    {
        var w = Installed();
        arrange?.Invoke(w);
        w.Fake.Files.AddFile(InstalledCli, [1]);
        w.Fake.Files.AddDirectory(options.QueueDir);
        var run = await w.RunAsync(options, commands: Aghub);
        Assert.True(run.Exit == VerbRun.Clean, string.Join(" | ", run.Lines));
        return run.Lines;
    }
}
