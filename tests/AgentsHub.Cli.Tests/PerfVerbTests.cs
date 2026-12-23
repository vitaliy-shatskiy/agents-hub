using System.Globalization;
using System.Text.Json;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

public sealed class PerfVerbTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private readonly FakeHub _hub = new();
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-perf-").FullName;

    public PerfVerbTests()
    {
        _hub.Env["LOCALAPPDATA"] = _root;
    }

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private static string Month(DateTime at)
    {
        return at.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    }

    private void HookJournal(params string[] lines)
    {
        foreach (var month in lines.GroupBy(l => Month(HookRunJournal.Parse(l)?.At ?? Now.UtcDateTime), StringComparer.Ordinal))
            MonthFile(month.Key, [.. month]);
    }

    private void MonthFile(string month, string[] lines)
    {
        Append(Path.Combine(_root, "AgentsHub", "hook-journal", $"hook-runs-{month}.jsonl"), lines);
    }

    private void GateJournal(params string[] lines)
    {
        Append(Path.Combine(_root, "agentshub-gate", "journal.jsonl"), lines);
    }

    private static void Append(string path, string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.AppendAllText(path, string.Join('\n', lines) + "\n");
    }

    private static string Row(string verb, int ms, double? load, DateTimeOffset? at = null)
    {
        var l = load is { } v ? v.ToString(CultureInfo.InvariantCulture) : "null";
        var iso = (at ?? Now.AddHours(-1)).UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        return $$"""{"at":"{{iso}}","verb":"{{verb}}","ms":{{ms}},"runMs":{{ms}},"cpuMs":5,"load":{{l}},"power":"mains","cut":false}""";
    }

    /// <summary>A row as <c>hk test budget</c> writes it.</summary>
    private static string Gate(string kind, string id, double seconds, double? limit, double? cpu, DateTimeOffset at,
        string? log = null)
    {
        static string N(double? x)
        {
            return x is { } v ? v.ToString(CultureInfo.InvariantCulture) : "null";
        }

        var ms = at.ToUnixTimeMilliseconds();
        var iso = DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime
            .ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var logField = log is null ? "" : $",\"log\":{JsonSerializer.Serialize(log)}";
        return $$"""{"ms":{{ms}},"at":"{{iso}}","commit":"0123abcd","kind":"{{kind}}","id":"{{id}}","seconds":{{N(seconds)}},"limit":{{N(limit)}},"cpu":{{N(cpu)}},"power":{"mode":"eco","mains":"on","plan":"Balanced"}{{logField}}}""";
    }

    [Fact]
    public async Task Perf_HookJournal_P50P95AndMissesPerVerb_SplitAtFiftyPercentLoad_MalformedCounted()
    {
        HookJournal(Row("pre-tool", 100, 10), Row("pre-tool", 200, 20), Row("pre-tool", 400, 30),
            Row("pre-tool", 900, 80), Row("prompt", 1500, null), "{torn", "");

        var (exit, output, error) = await _hub.RunAsync("perf", "--days", "0");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal("""
                     hooks[3]{verb,load,runs,p50,p95,miss300}:
                       pre-tool,low,3,200,400,1
                       pre-tool,high,1,900,900,1
                       prompt,unknown,1,1500,1500,1
                     hooksMalformed: 1
                     flaky: no data

                     """.ReplaceLineEndings("\n"), output);
        Assert.Empty(_hub.Calls);
    }

    [Fact]
    public async Task Perf_NoJournals_NoDataForBoth_Exit0()
    {
        var (exit, output, _) = await _hub.RunAsync("perf");

        Assert.Equal((0, "hooks: no data\nflaky: no data\n"), (exit, output));
    }

    [Fact]
    public async Task Perf_GateJournal_ListsEachIdAndKindWithCounts_UnknownKindCounted()
    {
        const string slowTest = "dotnet:AgentsHub.Cli.Tests.PerfVerbTests.Perf_X";
        const string retried = "dotnet:AgentsHub.Cli.Tests.HookExeTests.Run_Y";
        GateJournal(
            Gate("slow", slowTest, 6.5, 5, 40.2, Now.AddDays(-2)),
            Gate("slow", slowTest, 7, 5, 30, Now.AddDays(-1), @"C:\gate\run-1.log"),
            Gate("passed-after-retry", retried, 1.2, null, null, Now.AddHours(-3)),
            Gate("slow", "step:dotnet", 130.4, 120, 22.5, Now.AddDays(-3)),
            Gate("some-future-kind", "step:web-test", 9, 5, 10, Now.AddHours(-2)),
            "{torn");

        var (exit, output, error) = await _hub.RunAsync("--json", "perf", "--days", "7");

        Assert.Equal((0, ""), (exit, error));
        using var doc = JsonDocument.Parse(output);
        var flaky = doc.RootElement.GetProperty("flaky").EnumerateArray()
            .Select(f => (f.GetProperty("name").GetString(), f.GetProperty("kind").GetString(),
                f.GetProperty("count").GetInt32(), f.GetProperty("maxSeconds").GetDouble(),
                f.TryGetProperty("log", out var log) && log.ValueKind == JsonValueKind.String ? log.GetString() : null))
            .ToList();
        Assert.Equal(
        [
            (slowTest, "slow", 2, 7d, @"C:\gate\run-1.log"),
            (retried, "passed-after-retry", 1, 1.2d, null),
            ("step:dotnet", "slow", 1, 130.4d, null)
        ], flaky);
        Assert.Equal((1, 1), (doc.RootElement.GetProperty("flakyMalformed").GetInt32(),
            doc.RootElement.TryGetProperty("flakyUnknownKinds", out var unknown) ? unknown.GetInt32() : -1));
    }

    [Fact]
    public async Task Perf_GateJournalText_NamesTheUnknownKindCount()
    {
        GateJournal(Gate("slow", "step:dotnet", 130.4, 120, 22.5, Now.AddDays(-1)),
            Gate("some-future-kind", "step:dotnet", 9, 5, 10, Now.AddHours(-2)));

        var (_, output, _) = await _hub.RunAsync("perf");

        Assert.Contains("\"step:dotnet\",slow,1,130.4,", output, StringComparison.Ordinal);
        Assert.EndsWith("flakyUnknownKinds: 1\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Perf_DaysWindow_LeavesOlderRowsOut()
    {
        HookJournal(Row("end", 50, 5, Now.AddDays(-1)), Row("end", 70, 5, Now.AddDays(-9)));

        var (_, output, _) = await _hub.RunAsync("perf", "--days", "7");

        Assert.StartsWith("hooks[1]{verb,load,runs,p50,p95,miss300}:\n  end,low,1,50,50,0\n", output,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Perf_DaysZero_ReadsOnlyTheMonthFilesOfTheLastFiveWeeks()
    {
        HookJournal(Row("end", 50, 5, Now.AddDays(-1)), Row("end", 60, 5, Now.AddDays(-34)),
            Row("end", 70, 5, Now.AddDays(-40)));
        MonthFile(Month(Now.AddMonths(-3).UtcDateTime), ["{torn"]);

        var (exit, output, _) = await _hub.RunAsync("perf", "--days", "0");

        Assert.Equal((0, "hooks[1]{verb,load,runs,p50,p95,miss300}:\n  end,low,2,50,60,0\nflaky: no data\n"),
            (exit, output));
    }

    [Fact]
    public async Task Perf_DaysOverFiveWeeks_UsageError()
    {
        var (exit, _, error) = await _hub.RunAsync("perf", "--days", "36");

        Assert.NotEqual(0, exit);
        Assert.Contains("--days", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Perf_Json_HooksAndNullFlaky()
    {
        HookJournal(Row("end", 50, 5));

        var (exit, output, _) = await _hub.RunAsync("--json", "perf", "--days", "0");

        Assert.Equal(0, exit);
        using var doc = JsonDocument.Parse(output);
        var hook = Assert.Single(doc.RootElement.GetProperty("hooks").EnumerateArray().ToList());
        Assert.Equal(("end", "low", 1, 50d), (hook.GetProperty("verb").GetString(), hook.GetProperty("load").GetString(),
            hook.GetProperty("runs").GetInt32(), hook.GetProperty("p95").GetDouble()));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("flaky").ValueKind);
    }

    [Fact]
    public async Task Perf_NoLocalAppData_Exit2()
    {
        _hub.Env["LOCALAPPDATA"] = null;

        var (exit, output, error) = await _hub.RunAsync("perf");

        Assert.Equal((2, ""), (exit, output));
        Assert.StartsWith("error: LOCALAPPDATA is not set", error, StringComparison.Ordinal);
    }
}
