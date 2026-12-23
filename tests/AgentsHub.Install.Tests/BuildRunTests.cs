using AgentsHub.Install.Machine;
using AgentsHub.Install.Publish;
using AgentsHub.Install.Tests.Fakes;

namespace AgentsHub.Install.Tests;

/// <summary>A failed build tool says why: the installer is the only place its output is ever seen.</summary>
public sealed class BuildRunTests
{
    private const string Clash = @"C:\repo\A.csproj : error MSB3021: Unable to copy file ""a.dll""";

    [Fact]
    public async Task Run_CompilerErrors_NamedOnceWithoutTheWarnings()
    {
        var reason = await FailWithAsync($"A.cs(1,1): warning MA0048: a name\n{Clash}\r\n{Clash}\n", "");

        Assert.Equal($"dotnet publish exited 1\n  {Clash}", reason);
    }

    [Fact]
    public async Task Run_NoErrorLine_TheEndOfTheOutput()
    {
        var said = string.Join('\n', Enumerable.Range(1, 30).Select(i => $"line {i}"));

        var reason = await FailWithAsync(said, "the last word\n");

        Assert.StartsWith("dotnet publish exited 1\n  line 22\n", reason, StringComparison.Ordinal);
        Assert.EndsWith("\n  line 30\n  the last word", reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_SilentFailure_TheExitCodeAlone()
    {
        Assert.Equal("dotnet publish exited 1", await FailWithAsync("", " \n"));
    }

    [Theory]
    [InlineData("MSBuildSDKsPath")]
    [InlineData("MSBuildExtensionsPath")]
    [InlineData("DOTNET_HOST_PATH")]
    public async Task Run_StartedByAnotherSdk_ItsVariablesAreNotInherited(string variable)
    {
        var fake = new FakeMachine();

        await BuildRun.RunAsync(fake.Machine.Processes, @"C:\dotnet\dotnet.exe", ["publish"], @"C:\repo",
            new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase), "dotnet publish", TestContext.Current.CancellationToken);

        Assert.Contains(Assert.Single(fake.Processes.Requests).RemovedPrefixes,
            p => variable.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<string?> FailWithAsync(string output, string error)
    {
        var fake = new FakeMachine();
        fake.Processes.Respond = _ => new ProcessResult(1, output, error, false);
        return await BuildRun.RunAsync(fake.Machine.Processes, @"C:\dotnet\dotnet.exe", ["publish"], @"C:\repo",
            new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase), "dotnet publish", TestContext.Current.CancellationToken);
    }
}
