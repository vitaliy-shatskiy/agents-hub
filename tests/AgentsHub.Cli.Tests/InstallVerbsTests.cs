using AgentsHub.Cli.Verbs.Installer;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

public sealed class InstallVerbsTests
{
    [Theory]
    [InlineData("install")]
    [InlineData("install --apply")]
    [InlineData("install uninstall --apply")]
    [InlineData("install restart")]
    [InlineData(@"install flip-grant C:\dir")]
    [InlineData(@"install flip-revoke C:\dir --apply")]
    [InlineData(@"install restore-access C:\dir\card.md")]
    [InlineData(@"install flip-accept C:\dir\card.md")]
    public async Task NotElevated_Exit2_BeforeAnyMachineRead(string line)
    {
        var args = line.Split(' ');
        var calls = new List<string>();
        var made = 0;
        var install = new InstallHost(() => false, () =>
        {
            made++;
            return RecordingMachine.Create(calls);
        });

        var (exit, stdout, stderr) = await RunAsync(args, install);

        Assert.Equal(2, exit);
        Assert.Contains("not elevated: run from an elevated terminal", stderr, StringComparison.Ordinal);
        Assert.Equal("", stdout);
        Assert.Equal(0, made);
        Assert.Empty(calls);
    }

    [Theory]
    [InlineData("install", "flip-grant", @"C:\dir", "--data-dir", @"C:\data")]
    [InlineData("install", "flip-revoke", @"C:\dir", "--remove-account")]
    [InlineData("install", "restore-access", @"C:\dir", "--flip-grant", @"C:\other")]
    [InlineData("install", "uninstall", "--wipe-data")]
    [InlineData("install", "--no-such-option")]
    [InlineData("install", "--data-dir", @"C:\other", "uninstall", "--apply")]
    [InlineData("install", "--enable", "Graph", "flip-grant", @"C:\dir", "--apply")]
    [InlineData("install", "--apply", "uninstall")]
    [InlineData("install", "--json", "restart")]
    [InlineData("install", "flip-grant", @"C:\dir", "--json")]
    public async Task MixedOrUnknownOption_Exit2_NothingRead(params string[] args)
    {
        var calls = new List<string>();
        var install = new InstallHost(() => true, () => RecordingMachine.Create(calls));

        var (exit, _, stderr) = await RunAsync(args, install);

        Assert.Equal(2, exit);
        Assert.Contains("error:", stderr, StringComparison.Ordinal);
        Assert.Empty(calls);
    }

    [Fact]
    public void OperationsDoc_NamesEveryInstallVerb()
    {
        var operations = File.ReadAllText(Path.Combine(RepoRoot.Find(), "docs", "operations.md"));
        foreach (var verb in new[]
                 {
                     "aghub install --apply", "aghub install uninstall", "aghub install restart", "aghub install flip-grant",
                     "aghub install flip-revoke", "aghub install restore-access", "aghub install flip-accept",
                 })
            Assert.Contains(verb, operations, StringComparison.Ordinal);
    }

    private static async Task<(int Exit, string Out, string Error)> RunAsync(string[] args, InstallHost install)
    {
        await using var output = new StringWriter();
        await using var error = new StringWriter();
        var host = new CliHost(output, error, _ => null, Path.GetTempPath(),
            () => throw new InvalidOperationException("an install verb never calls the hub"));
        var exit = await Aghub.RunAsync(args, host, install, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }
}
