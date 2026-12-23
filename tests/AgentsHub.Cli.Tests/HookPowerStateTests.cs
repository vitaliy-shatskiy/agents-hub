using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

public sealed class HookPowerStateTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-power-").FullName;

    private string Flag => Path.Combine(_root, "power-mode.json");

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private string Read()
    {
        return HookPowerState.Read(name => string.Equals(name, HookPowerState.FlagVariable, StringComparison.Ordinal) ? Flag : null, Now);
    }

    [Theory]
    [InlineData("""{"mode":"eco","battery":{"mains":false}}""", "eco")]
    [InlineData("""{"mode":"emergency"}""", "eco")]
    [InlineData("""{"mode":"eco","until":"2026-11-20T11:00:00Z","battery":{"mains":false}}""", "battery")]
    [InlineData("""{"mode":"normal","battery":{"mains":false}}""", "battery")]
    [InlineData("""{"mode":"normal","battery":{"mains":true}}""", "mains")]
    [InlineData("""{"mode":"max"}""", "mains")]
    [InlineData("""not json""", "unknown")]
    [InlineData("""[1]""", "unknown")]
    public void Read_Flag_State(string flag, string expected)
    {
        File.WriteAllText(Flag, flag);

        Assert.Equal(expected, Read());
    }

    [Fact]
    public void Read_NoFlagFile_Mains()
    {
        Assert.Equal("mains", Read());
    }

    [Fact]
    public void FlagPath_Unset_NoGuessedPath_Unknown()
    {
        Directory.CreateDirectory(Path.Combine(_root, "PowerMode"));
        File.WriteAllText(Path.Combine(_root, "PowerMode", "power-mode.json"), """{"mode":"eco"}""");
        string? Machine(string name)
        {
            return name is "ProgramData" or "USERPROFILE" or "LOCALAPPDATA" or "APPDATA" ? _root : null;
        }

        Assert.Null(HookPowerState.FlagPath(Machine));
        Assert.Equal("unknown", HookPowerState.Read(Machine, Now));
    }
}
