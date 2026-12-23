using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary><c>aghub atlas push</c> has no default landscape configuration: <c>--config</c> names it.</summary>
public sealed class AtlasPushConfigRequiredTests : IDisposable
{
    private readonly string _tmp = Directory.CreateTempSubdirectory("aghub-atlas-config-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_tmp);
    }

    [Fact]
    public async Task Push_WithoutConfig_IsAUsageError_EvenWithAConfigUnderTheCwd_AndAsksTheHubNothing()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_tmp, "tools", "landscape")).FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "landscape.config.local.json"),
            """{ "sources": { "rules": { "registry": false } }, "project": false }""",
            TestContext.Current.CancellationToken);
        var hub = new FakeHub
        { Replies = { ["AtlasPush"] = _ => new AtlasPushReply { HarnessOrgId = 7, Format = AtlasPushLimits.Format } } };

        var (exit, _, error) = await hub.RunAsync("atlas", "push", "--cwd", _tmp, "--home", _tmp);

        Assert.Equal(2, exit);
        Assert.Contains("--config", error, StringComparison.Ordinal);
        Assert.Empty(hub.Calls);
    }
}
