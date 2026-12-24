using System.Globalization;
using AgentsHub.Search.Embeddings;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.Search.Tests;

public sealed class EcoSignalTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("aghub-eco-").FullName;
    private readonly List<string> _log = [];

    private readonly FakeTimeProvider _time =
        new(DateTimeOffset.Parse("2026-10-07T06:00:00Z", CultureInfo.InvariantCulture));

    public void Dispose()
    {
        TempDirs.DeleteTree(_dir);
    }

    private FlagEcoSignal Signal(string? json)
    {
        var path = Path.Combine(_dir, "power-mode.json");
        if (json is not null)
            File.WriteAllText(path, json);
        return new FlagEcoSignal(path, _time, _log.Add);
    }

    /// <summary>The embedding is exempt from the eco rule: eco runs it, and the state still reads eco for the site.</summary>
    [Fact]
    public void EcoFlag_DoesNotPause_StateStillEco()
    {
        var signal = Signal("""{"mode": "eco", "source": "manual"}""");
        Assert.False(signal.Paused);
        Assert.Equal("eco", signal.State?.Mode);
        Assert.Empty(_log);
    }

    [Fact]
    public void EmergencyFlag_Pauses()
    {
        Assert.True(Signal("""{"Mode": "EMERGENCY"}""").Paused);
    }

    [Theory]
    [InlineData("""{"mode": "normal"}""")]
    [InlineData("""{"mode": "max"}""")]
    // the field is "until", as the flag's writers spell it
    [InlineData(
        """{"mode": "emergency", "since": "2026-10-07T04:00:00Z", "until": "2026-10-07T05:00:00Z"}""")]
    [InlineData(
        """{"mode": "emergency", "since": "2026-10-07T04:00:00Z", "until": "2026-10-07T06:00:00Z"}""")]
    [InlineData("""{"mode": "eco", "since": "2026-10-07T04:00:00Z", "until": "2026-10-07T07:00:00Z"}""")]
    [InlineData(null)]
    public void NormalFlag_Runs(string? json)
    {
        Assert.False(Signal(json).Paused);
    }

    [Fact]
    public void UnreadableFlag_Paused_LoggedOncePerStreak_ResumesWhenNormal()
    {
        var signal = Signal("{ not json");
        Assert.True(signal.Paused);
        Assert.True(signal.Paused);
        Assert.Contains(Path.Combine(_dir, "power-mode.json"), Assert.Single(_log), StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(_dir, "power-mode.json"), """{"mode": "normal"}""");
        Assert.False(signal.Paused);
        File.WriteAllText(Path.Combine(_dir, "power-mode.json"), "[]");
        Assert.True(signal.Paused);
        Assert.Equal(2, _log.Count);
    }

    [Theory]
    [InlineData("""{"mode": "emergency", "until": 1791349200}""", false)]
    [InlineData("""{"mode": "emergency", "until": 1791349200000}""", false)]
    [InlineData("""{"mode": "emergency", "until": 1791356400}""", true)]
    [InlineData("""{"mode": "emergency", "until": 1791356400000.0}""", true)]
    [InlineData("""{"mode": "emergency", "until": true}""", true)]
    public void NumericUntil(string json, bool paused)
    {
        Assert.Equal(paused, Signal(json).Paused);
        Assert.Empty(_log);
    }

    [Theory]
    [InlineData(
        """{"mode": "emergency", "since": "2026-10-07T05:30:00+03:00", "until": "2026-10-07T07:00:00Z", "source": "manual", "by": "manual"}""",
        true)]
    [InlineData("""{"mode": "eco", "since": "2026-10-07T05:30:00Z", "source": "station"}""",
        false)]
    [InlineData(
        """{"mode": "emergency", "since": "2026-10-07T05:30:00Z", "source": "station", "replaced": {"since": "2026-10-07T05:00:00Z", "until": "2026-10-07T08:00:00Z"}}""",
        true)]
    [InlineData("""{"mode": "normal", "since": "2026-10-07T05:30:00Z", "source": "station"}""", false)]
    [InlineData("""{"mode": "eco", "since": "2026-10-07T04:00:00Z", "untilAt": "2026-10-07T05:00:00Z"}""",
        false)]
    [InlineData("""{"mode": "emergency", "since": "2026-10-07T04:00:00Z", "untilAt": "2026-10-07T05:00:00Z"}""",
        true)]
    public void RealFlagShapes(string json, bool paused)
    {
        Assert.Equal(paused, Signal(json).Paused);
    }

    [Theory]
    [InlineData("""{"mode": "eco", "since": "2026-10-07T05:30:00Z", "source": "station"}""", "2026-10-07T05:30:00Z")]
    [InlineData("""{"mode": "emergency", "since": 1791351000}""", "2026-10-07T05:30:00Z")]
    [InlineData("""{"mode": "eco", "until": "2026-10-07T07:00:00Z"}""", null)]
    [InlineData("""{"mode": "eco", "since": "soon"}""", null)]
    public void Since_Read(string json, string? since)
    {
        Assert.Equal(since is null ? null : DateTimeOffset.Parse(since, CultureInfo.InvariantCulture),
            Signal(json).State?.Since);
        Assert.Empty(_log);
    }

    [Fact]
    public void FlagDirectoryMissing_Normal_NotLogged()
    {
        var signal = new FlagEcoSignal(Path.Combine(_dir, "no-such-profile", ".claude", "power-mode.json"), _time,
            _log.Add);
        Assert.False(signal.Paused);
        Assert.Empty(_log);
    }

    /// <summary>A flag the hub's account may not open is told apart from no flag: logged once, embedding paused. A directory at the path raises the same <see cref="UnauthorizedAccessException" /> as an ACL denial.</summary>
    [Fact]
    public void FlagNotAccessible_Paused_LoggedOnce()
    {
        var path = Path.Combine(_dir, "power-mode.json");
        Directory.CreateDirectory(path);
        var signal = new FlagEcoSignal(path, _time, _log.Add);
        Assert.True(signal.Paused);
        Assert.True(signal.Paused);
        Assert.Contains("not accessible", Assert.Single(_log), StringComparison.Ordinal);
    }
}