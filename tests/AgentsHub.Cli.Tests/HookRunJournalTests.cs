using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

public sealed class HookRunJournalTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-journal-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Fact]
    public void Line_ThenParse_RoundTrips_UnknownLoadAsNull()
    {
        var run = new HookRun(new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc), "prompt", 812, 790, null, null,
            "battery", true);

        var line = System.Text.Encoding.UTF8.GetString(HookRunJournal.Line(run));

        Assert.EndsWith("\n", line, StringComparison.Ordinal);
        Assert.Contains("\"load\":null", line, StringComparison.Ordinal);
        Assert.Equal(run, HookRunJournal.Parse(line.TrimEnd('\n')));
    }

    [Fact]
    public void Read_MalformedLines_SkippedAndCounted()
    {
        var read = HookRunJournal.Read(
        [
            """{"at":"2026-11-20T12:00:00Z","verb":"end","ms":40}""",
            """{"at":"2026-11-20T12:00:00Z","verb":"end","ms":4""",
            """{"verb":"end","ms":40}""",
            """{"at":"2026-11-20T12:00:00Z","verb":"end","ms":"40"}""",
            "",
            "[]"
        ]);

        Assert.Equal((1, 4), (read.Runs.Count, read.Malformed));
        Assert.Equal((40d, "unknown", false), (read.Runs[0].RunMs, read.Runs[0].Power, read.Runs[0].Cut));
    }

    [Fact]
    public void PathUnder_LocalAppData_TheJournalsOwnDirectory()
    {
        Assert.Equal(Path.Combine(@"C:\L", "AgentsHub", "hook-journal", "hook-runs.jsonl"), HookRunJournal.PathUnder(@"C:\L"));
    }

    [Fact]
    public void ReadRecent_NoMonthFile_NullNotEmpty()
    {
        var now = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

        Assert.Null(HookRunJournal.ReadRecent(Path.Combine(_root, "none", HookRunJournal.FileName), now.AddDays(-7), now));
    }

    [Fact]
    public void MonthFile_BesideTheJournal_MonthOfReadsItBack_OtherNamesNull()
    {
        var file = HookRunJournal.MonthFile(@"C:\L\hook-runs.jsonl", new DateTime(2026, 2, 28, 23, 59, 0, DateTimeKind.Utc));

        Assert.Equal(@"C:\L\hook-runs-2026-02.jsonl", file);
        Assert.Equal(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), HookRunJournal.MonthOf(file));
        Assert.Equal((DateTime?)null, HookRunJournal.MonthOf(@"C:\L\hook-runs.jsonl"));
        Assert.Equal((DateTime?)null, HookRunJournal.MonthOf(@"C:\L\hook-runs-2026-13.jsonl"));
        Assert.Equal((DateTime?)null, HookRunJournal.MonthOf(@"C:\L\hook-runs-2026-02.jsonl.bak"));
    }

    [Fact]
    public void Percentile_NearestRank()
    {
        double[] values = [.. Enumerable.Range(1, 20).Select(i => (double)i)];

        Assert.Equal((10d, 19d, 20d), (HookRunStats.Percentile(values, 50), HookRunStats.Percentile(values, 95),
            HookRunStats.Percentile(values, 100)));
        Assert.True(double.IsNaN(HookRunStats.Percentile([], 95)));
    }

    [Fact]
    public void ByVerbAndLoad_SplitsAtFiftyPercent_CountsMissesOverThreeHundred()
    {
        var at = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
        HookRun Run(double ms, double? load)
        {
            return new HookRun(at, "pre-tool", ms, ms, null, load, "mains", false);
        }

        var rows = HookRunStats.ByVerbAndLoad([Run(100, 10), Run(301, 49.9), Run(300, 50), Run(50, null)]);

        Assert.Equal(
            [
                new HookRunSummary("pre-tool", "low", 2, 100, 301, 1),
                new HookRunSummary("pre-tool", "high", 1, 300, 300, 0),
                new HookRunSummary("pre-tool", "unknown", 1, 50, 50, 0)
            ], rows);
    }
}
