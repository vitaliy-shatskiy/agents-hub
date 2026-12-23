namespace AgentsHub.EndToEnd.Tests;

/// <summary>Which stderr lines of a spawned hook <see cref="CliTestEnv" /> leaves out.</summary>
public sealed class JournalCapLineTests
{
    [Theory]
    [InlineData("aghub hook post-tool: run journal not written: the write outlasted 100 ms\r\n", "")]
    [InlineData("aghub hook end: run journal not written: access denied\n", "aghub hook end: run journal not written: access denied\n")]
    [InlineData("first\naghub hook prompt: run journal not written: the write outlasted 100 ms\nlast\n", "first\nlast\n")]
    public void WithoutJournalCap_DropsOnlyTheOutlastedLine(string stderr, string kept)
    {
        Assert.Equal(kept, CliTestEnv.WithoutJournalCap(stderr));
    }
}
