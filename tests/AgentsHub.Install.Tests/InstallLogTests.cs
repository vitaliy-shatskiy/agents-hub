using AgentsHub.Install.Grants;
using AgentsHub.Install.Tests.Fakes.Grants;

namespace AgentsHub.Install.Tests;

public sealed class InstallLogTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "version": 1, "grants": null }""")]
    [InlineData("""{ "grants": {} }""")]
    [InlineData("[]")]
    public void Read_FileWithoutAGrantsArray_Throws(string json)
    {
        var w = new GrantWorld();
        w.WriteLog(json);

        var refused = Assert.Throws<InvalidDataException>(() => InstallLog.Read(w.Fake.Machine.Files, GrantWorld.LogPath));

        Assert.Contains(GrantWorld.LogPath, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_EmptyGrantsArray_NoRows()
    {
        var w = new GrantWorld();
        w.WriteLog("""{ "version": 1, "grants": [] }""");

        Assert.Empty(InstallLog.Read(w.Fake.Machine.Files, GrantWorld.LogPath).Rows);
    }
}