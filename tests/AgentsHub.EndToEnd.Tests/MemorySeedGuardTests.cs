extern alias seed;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using seed::MemorySeed;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     MemorySeed (the web smoke's seed) refuses the installed hub's database and a run without a pipe of its own, before
///     it builds
///     the core. The refusals are checked on the pure guard: no test here starts the seed with arguments that would reach
///     the installed
///     hub if the guard were gone.
/// </summary>
public sealed class MemorySeedGuardTests : IDisposable
{
    private const string Installed = @"C:\ProgramData\AgentsHub";
    private const string Pipe = "--Hub:PipeName=agents-hub-web-e2e-1-seed";

    /// <summary><c>MemorySeed.exe</c> in its project's output for this test build's configuration.</summary>
    private static readonly string Exe = Path.Combine(RepoRoot.Find(), "tests", "MemorySeed", "bin",
        Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)))!,
        "net11.0", "MemorySeed.exe");

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-seedguard-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private static string? Refusal(params string[] args)
    {
        return SeedGuard.Refusal(args, [Installed]);
    }

    [Fact]
    public void ATestDatabaseAndAPipeOfItsOwn_AreAccepted()
    {
        Assert.Null(Refusal($"--Hub:DataPath={Path.Combine(_root, "data", "hub.db")}", "--Memory:Enabled=true", Pipe));
    }

    [Theory]
    [InlineData(@"C:\ProgramData\AgentsHub\data\hub.db")]
    [InlineData(@"c:\programdata\agentshub\DATA\hub.db")]
    [InlineData(@"C:/ProgramData/AgentsHub/data/hub.db")]
    [InlineData(@"C:\ProgramData\AgentsHub")]
    [InlineData(@"C:\ProgramData\AgentsHub\")]
    [InlineData(@"C:\ProgramData\Other\..\AgentsHub\preflight\1\hub.db")]
    [InlineData(@"\\?\C:\ProgramData\AgentsHub\data\hub.db")]
    public void ADataPathInsideTheInstalledHubsFolder_IsRefused(string path)
    {
        var why = Refusal($"--Hub:DataPath={path}", Pipe);

        Assert.NotNull(why);
        Assert.Contains("installed hub", why, StringComparison.Ordinal);
        Assert.Contains(Installed, why, StringComparison.Ordinal);
    }

    [Fact]
    public void ADataPathBesideTheInstalledHubsFolder_IsAccepted()
    {
        Assert.Null(Refusal(@"--Hub:DataPath=C:\ProgramData\AgentsHubTest\hub.db", Pipe));
    }

    [Fact]
    public void AnEnvironmentVariableInTheDataPath_IsExpandedAsTheCoreExpandsIt()
    {
        var installed = SeedGuard.InstalledDataDirs;

        var why = SeedGuard.Refusal([@"--Hub:DataPath=%ProgramData%\AgentsHub\data\hub.db", Pipe], installed);

        Assert.NotNull(why);
        Assert.Contains("installed hub", why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--Memory:Enabled=true")]
    [InlineData("--Hub:DataPath=")]
    public void NoDataPath_IsRefused(string arg)
    {
        Assert.Contains("--Hub:DataPath=<test database> is required", Refusal(arg, Pipe), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--Memory:Enabled=true")]
    [InlineData("--Hub:PipeName=")]
    public void NoPipeName_IsRefused(string arg)
    {
        var why = Refusal($"--Hub:DataPath={Path.Combine(_root, "hub.db")}", arg);

        Assert.NotNull(why);
        Assert.Contains("--Hub:PipeName=", why, StringComparison.Ordinal);
        Assert.Contains("is required", why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("agents-hub")]
    [InlineData("Agents-Hub")]
    [InlineData("agents-hub.swap-0123456789abcdef0123456789abcdef")]
    public void TheInstalledHubsPipe_IsRefused(string pipe)
    {
        var why = Refusal($"--Hub:DataPath={Path.Combine(_root, "hub.db")}", $"--Hub:PipeName={pipe}");

        Assert.NotNull(why);
        Assert.Contains("installed hub's pipe", why, StringComparison.Ordinal);
    }

    // the configuration takes the last value of a key and reads keys without case, "/key=value", "key=value" and "--key value" too:
    // the guard reads one "<key>=<value>" per key, or refuses
    [Theory]
    [InlineData(@"--Hub:DataPath={0}", @"--hub:datapath=C:\ProgramData\AgentsHub\data\hub.db")]
    [InlineData(@"--Hub:DataPath={0}", @"/Hub:DataPath=C:\ProgramData\AgentsHub\data\hub.db")]
    [InlineData(@"--Hub:DataPath={0}", @"Hub:DataPath=C:\ProgramData\AgentsHub\data\hub.db")]
    [InlineData(@"--Hub:DataPath={0}", @"--Hub:DataPath")]
    [InlineData(@"--Hub:DataPath={0}", @"--Hub:PipeName=agents-hub")]
    [InlineData(@"--Hub:DataPath={0}", @"/hub:pipename")]
    [InlineData(@"--Memory:Enabled", @"--Hub:DataPath={0}")]
    public void AKeyGivenTwiceOrWithoutItsValue_IsRefused(string first, string second)
    {
        var why = Refusal(string.Format(CultureInfo.InvariantCulture, first, Path.Combine(_root, "hub.db")), Pipe,
            second);

        Assert.NotNull(why);
        Assert.Contains("once", why, StringComparison.Ordinal);
    }

    /// <summary>
    ///     The program asks the guard first: a refused run exits 2 with the sentence and leaves no database behind. The
    ///     arguments
    ///     name only the temp root and a pipe of this test, so a seed without the guard would open nothing else.
    /// </summary>
    [Fact]
    public async Task ARefusedRun_Exits2WithTheSentence_BeforeAnythingIsOpenedOrWritten()
    {
        var db = Path.Combine(_root, "data", "hub.db");
        var info = new ProcessStartInfo(Exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = _root
        };
        foreach (var arg in new[]
                 {
                     $"--Hub:DataPath={db}", $"--Hub:DataPath={db}",
                     $"--Hub:PipeName=agents-hub-seedguard-{Guid.NewGuid():N}", "--Logging:LogLevel:Default=Warning"
                 })
            info.ArgumentList.Add(arg);

        var (exit, _, error) = await AghubRunner.RunAsync(info);

        Assert.Equal(2, exit);
        Assert.Contains("MemorySeed: --Hub:DataPath is given 2 times", error, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }
}