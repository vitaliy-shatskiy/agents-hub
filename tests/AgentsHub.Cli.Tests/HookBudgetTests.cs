using System.Text.Json;
using AgentsHub.TestSupport;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.Cli.Tests;

public sealed class HookBudgetTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-budget-").FullName;

    private string LogPath => Path.Combine(_root, "local", "AgentsHub", HookCommand.CutLogFile);

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    /// <summary>A host whose clock stands still unless <paramref name="clock" /> moves: a loaded machine spends no cap.</summary>
    private static (HookHost Host, StringWriter Error) Host(string? local, FakeTimeProvider? clock = null)
    {
        var hub = new FakeHub();
        if (local is not null)
            hub.Env["LOCALAPPDATA"] = local;
        var error = new StringWriter { NewLine = "\n" };
        return (
            new HookHost(new StringWriter(), error, name => hub.Env.GetValueOrDefault(name), () => hub)
            { Clock = clock ?? new FakeTimeProvider() }, error);
    }

    [Fact]
    public void BudgetFor_Prompt_IsThePromptBudget_UnderTheTwelveSecondTimeout()
    {
        Assert.Equal(HookCommand.PromptBudget, HookCommand.BudgetFor(["prompt"]));
        Assert.True(HookCommand.PromptBudget <= TimeSpan.FromSeconds(10) &&
                    HookCommand.PromptBudget > HookCommand.Budget);
    }

    /// <summary>CLI start and the hub connect take most of 300 ms; Claude Code gives this hook 2 s.</summary>
    [Fact]
    public void BudgetFor_PreTool_IsThePreToolBudget_UnderTheTwoSecondTimeout()
    {
        Assert.Equal(HookCommand.PreToolBudget, HookCommand.BudgetFor(["pre-tool"]));
        Assert.True(HookCommand.PreToolBudget < TimeSpan.FromSeconds(2) &&
                    HookCommand.PreToolBudget > HookCommand.Budget);
    }

    [Theory]
    [InlineData("post-tool")]
    [InlineData("session-start")]
    [InlineData("end")]
    public void BudgetFor_OtherVerbs_IsTheShortBudget(string verb)
    {
        Assert.Equal(HookCommand.Budget, HookCommand.BudgetFor([verb]));
    }

    [Fact]
    public void BudgetFor_PromptWithMoreArguments_IsTheShortBudget()
    {
        Assert.Equal(HookCommand.Budget, HookCommand.BudgetFor(["prompt", "x"]));
    }

    [Fact]
    public async Task LogCut_TwoCuts_TwoJsonLines()
    {
        var (host, error) = Host(Path.Combine(_root, "local"));
        await HookCommand.LogCutAsync(host, "prompt", TimeSpan.FromMilliseconds(1503));
        await HookCommand.LogCutAsync(host, "prompt", TimeSpan.FromMilliseconds(1510));

        var lines = await File.ReadAllLinesAsync(LogPath, TestContext.Current.CancellationToken);
        Assert.Equal(2, lines.Length);
        using var first = JsonDocument.Parse(lines[0]);
        Assert.Equal("prompt", first.RootElement.GetProperty("verb").GetString());
        Assert.Equal(1503, first.RootElement.GetProperty("ms").GetInt32());
        Assert.True(first.RootElement.GetProperty("at").GetDateTimeOffset().Offset == TimeSpan.Zero);
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public async Task LogCut_CapSpentOnTheHostsClock_OneStderrLine()
    {
        // each reading of this clock moves it a second, past the cap
        var (host, error) = Host(Path.Combine(_root, "local"), new FakeTimeProvider { AutoAdvanceAmount = TimeSpan.FromSeconds(1) });

        await HookCommand.LogCutAsync(host, "prompt", TimeSpan.FromMilliseconds(1503));

        Assert.StartsWith("aghub hook prompt: cut log not written: ", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LogCut_FileHeldOpenByAnotherWriter_StillAppends()
    {
        var (host, error) = Host(Path.Combine(_root, "local"));
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
        await using (var other = new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            await HookCommand.LogCutAsync(host, "prompt", TimeSpan.FromMilliseconds(1500));
        }

        Assert.Single(await File.ReadAllLinesAsync(LogPath, TestContext.Current.CancellationToken));
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public async Task LogCut_PathTheFileSystemRefuses_OneStderrLine_NoThrow()
    {
        var (host, error) = Host(Path.Combine(_root, "bad\0dir"));

        await HookCommand.LogCutAsync(host, "prompt", TimeSpan.FromMilliseconds(1500));

        Assert.StartsWith("aghub hook prompt: cut log not written: ", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LogCut_NoLocalAppData_WritesNothing()
    {
        var (host, error) = Host(null);
        await HookCommand.LogCutAsync(host, "prompt", TimeSpan.FromMilliseconds(1500));

        Assert.False(File.Exists(LogPath));
        Assert.Equal("", error.ToString());
    }
}