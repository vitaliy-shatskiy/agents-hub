using System.Globalization;
using System.Text;
using System.Text.Json;
using AgentsHub.Sessions.HookPerf;

namespace AgentsHub.Sessions.Tests;

public sealed class HookPerfJobTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-hookperf-").FullName;

    private string JournalPath => Path.Combine(_root, "hook-runs.jsonl");
    private string ResultPath => Path.Combine(_root, "data", HookPerfJob.ResultFile);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private HookPerfJob Job(SessionTestHost h, bool configured = true, string? project = "DM")
    {
        return new HookPerfJob(h.Ubt, configured ? JournalPath : null, project, Path.Combine(_root, "data"),
            h.Db.Time);
    }

    private static IEnumerable<string> Runs(SessionTestHost h, string verb, int count, double ms, TimeSpan ago,
        double? load = 20)
    {
        var at = (h.Db.Time.GetUtcNow() - ago).UtcDateTime;
        return Enumerable.Range(0, count).Select(i => Encoding.UTF8.GetString(HookRunJournal.Line(
            new HookRun(at.AddSeconds(-i), verb, ms, ms, 5, load, "mains", false))).TrimEnd('\n'));
    }

    private static string Month(DateTimeOffset at)
    {
        return at.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    }

    private string MonthPath(string month)
    {
        return Path.Combine(_root, $"hook-runs-{month}.jsonl");
    }

    private void Journal(SessionTestHost h, params IEnumerable<string>[] parts)
    {
        var now = h.Db.Time.GetUtcNow();
        foreach (var month in parts.SelectMany(p => p)
                     .GroupBy(l => Month(HookRunJournal.Parse(l) is { } run ? new DateTimeOffset(run.At) : now),
                         StringComparer.Ordinal))
            File.AppendAllLines(MonthPath(month.Key), month);
    }

    private static Task<IReadOnlyList<TaskView>> TasksAsync(SessionTestHost h)
    {
        return h.Ubt.ListAsync(new TaskQuery("DM", null, null), Ct);
    }

    private static readonly TimeSpan InWeek = TimeSpan.FromDays(1), InBaseline = TimeSpan.FromDays(10);

    [Fact]
    public async Task Run_P95ThirtyPercentWorseWith200Runs_FilesOneP2Task_WritesTheResultFile()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "pre-tool", 200, 130, InWeek), Runs(h, "pre-tool", 200, 100, InBaseline),
            Runs(h, "end", 200, 50, InWeek), Runs(h, "end", 200, 50, InBaseline).Append("{torn"));

        var outcome = await Job(h).RunAsync(null, Ct);

        Assert.True(outcome.Ok);
        var task = Assert.Single(await TasksAsync(h));
        Assert.Equal((HookPerfJob.Title("pre-tool"), Priority.P2), (task.Title, task.Priority));
        using var result = JsonDocument.Parse(await File.ReadAllTextAsync(ResultPath, Ct));
        Assert.Equal(("ok", 1), (result.RootElement.GetProperty("Outcome").GetString(),
            result.RootElement.GetProperty("Malformed").GetInt32()));
        Assert.Equal(task.DisplayId, Assert.Single(result.RootElement.GetProperty("Tasks").EnumerateArray().ToList())
            .GetString());
    }

    [Fact]
    public async Task Run_Twice_TheOpenTaskIsFoundNotFiledAgain()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "pre-tool", 200, 130, InWeek), Runs(h, "pre-tool", 200, 100, InBaseline));
        var job = Job(h);

        await job.RunAsync(null, Ct);
        var second = await job.RunAsync(null, Ct);

        var task = Assert.Single(await TasksAsync(h));
        Assert.Contains($"tasks [{task.DisplayId}]", second.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(119, 200, 200)] // 19 % worse: under 20 %
    [InlineData(200, 199, 200)] // a week of 199 runs
    [InlineData(200, 200, 199)] // a baseline of 199 runs
    public async Task Run_UnderTwentyPercentOrUnder200Runs_NoTask(double weekMs, int weekRuns, int baselineRuns)
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "prompt", weekRuns, weekMs, InWeek), Runs(h, "prompt", baselineRuns, 100, InBaseline));

        var outcome = await Job(h).RunAsync(null, Ct);

        Assert.True(outcome.Ok);
        Assert.Empty(await TasksAsync(h));
    }

    [Fact]
    public async Task Run_ExactlyTwentyPercentWorse_FilesATask()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "prompt", 200, 120, InWeek), Runs(h, "prompt", 200, 100, InBaseline));

        await Job(h).RunAsync(null, Ct);

        Assert.Single(await TasksAsync(h));
    }

    [Fact]
    public async Task Run_OnlyHighLoadRuns_TwentyPercentWorse_OneTask()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "pre-tool", 200, 240, InWeek, 80), Runs(h, "pre-tool", 200, 200, InBaseline, 90));

        await Job(h).RunAsync(null, Ct);

        var task = await DescribedAsync(h, Assert.Single(await TasksAsync(h)));
        Assert.Contains("high load", task.Description ?? "", StringComparison.Ordinal);
        Assert.DoesNotContain("low load", task.Description ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_HighRegressesLowDoesNot_TheTaskNamesOnlyHigh()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "pre-tool", 200, 900, InWeek, 50), Runs(h, "pre-tool", 200, 100, InBaseline, 90),
            Runs(h, "pre-tool", 200, 100, InWeek), Runs(h, "pre-tool", 200, 100, InBaseline));

        await Job(h).RunAsync(null, Ct);

        var task = await DescribedAsync(h, Assert.Single(await TasksAsync(h)));
        Assert.Equal(HookPerfJob.Title("pre-tool"), task.Title);
        Assert.Contains("high load", task.Description ?? "", StringComparison.Ordinal);
        Assert.DoesNotContain("low load", task.Description ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_BothBucketsRegress_OneTaskNamingBoth()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "pre-tool", 200, 900, InWeek, 60), Runs(h, "pre-tool", 200, 100, InBaseline, 60),
            Runs(h, "pre-tool", 200, 300, InWeek), Runs(h, "pre-tool", 200, 100, InBaseline));

        await Job(h).RunAsync(null, Ct);

        var task = await DescribedAsync(h, Assert.Single(await TasksAsync(h)));
        Assert.Contains("low load", task.Description ?? "", StringComparison.Ordinal);
        Assert.Contains("high load", task.Description ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_HighLoadWeekOf199Runs_NoTask()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "pre-tool", 199, 900, InWeek, 80), Runs(h, "pre-tool", 200, 100, InBaseline, 80));

        await Job(h).RunAsync(null, Ct);

        Assert.Empty(await TasksAsync(h));
    }

    [Fact]
    public async Task Run_UnknownLoadRegresses_NoTask()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "pre-tool", 300, 900, InWeek, null), Runs(h, "pre-tool", 300, 100, InBaseline, null));

        await Job(h).RunAsync(null, Ct);

        Assert.Empty(await TasksAsync(h));
    }

    private static Task<TaskView> DescribedAsync(SessionTestHost h, TaskView task)
    {
        return h.Ubt.GetTaskAsync(TaskRef.Parse(task.DisplayId), Ct);
    }

    [Fact]
    public async Task Run_RunsOlderThanFiveWeeks_LeftOut()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "end", 200, 130, InWeek), Runs(h, "end", 200, 100, TimeSpan.FromDays(36)));

        await Job(h).RunAsync(null, Ct);

        Assert.Empty(await TasksAsync(h));
    }

    [Fact]
    public async Task Run_ReadsOnlyTheMonthFilesOfTheLastFiveWeeks()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "pre-tool", 200, 130, InWeek), Runs(h, "pre-tool", 200, 100, InBaseline));
        await File.WriteAllTextAsync(MonthPath(Month(h.Db.Time.GetUtcNow().AddMonths(-3))), "{torn\n", Ct);

        var outcome = await Job(h).RunAsync(null, Ct);

        Assert.True(outcome.Ok);
        Assert.Single(await TasksAsync(h));
        using var result = JsonDocument.Parse(await File.ReadAllTextAsync(ResultPath, Ct));
        Assert.Equal(0, result.RootElement.GetProperty("Malformed").GetInt32());
    }

    [Fact]
    public async Task Run_NoJournalFile_NoData_OkAndNoTask()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();

        var outcome = await Job(h).RunAsync(null, Ct);

        Assert.Equal((true, "no-data"), (outcome.Ok, outcome.Detail.Split(':')[0]));
        Assert.Empty(await TasksAsync(h));
        using var result = JsonDocument.Parse(await File.ReadAllTextAsync(ResultPath, Ct));
        Assert.Equal(0, result.RootElement.GetProperty("Verbs").GetArrayLength());
    }

    [Fact]
    public async Task Run_NoJournalConfigured_NoData()
    {
        await using var h = await SessionTestHost.CreateAsync();

        var outcome = await Job(h, false).RunAsync(null, Ct);

        Assert.Equal("no-data: no hook journal is configured (HookPerf:Journal)", outcome.Detail);
    }

    [Fact]
    public async Task Run_NoProjectConfigured_MeasuresAndSaysSo_NoTask()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "pre-tool", 200, 130, InWeek), Runs(h, "pre-tool", 200, 100, InBaseline));

        var outcome = await Job(h, project: null).RunAsync(null, Ct);

        Assert.True(outcome.Ok);
        Assert.Contains("1 regressed, no task filed: no project is configured (HookPerf:Project)", outcome.Detail,
            StringComparison.Ordinal);
        Assert.Empty(await TasksAsync(h));
        using var result = JsonDocument.Parse(await File.ReadAllTextAsync(ResultPath, Ct));
        Assert.Contains(result.RootElement.GetProperty("Verbs").EnumerateArray(),
            v => v.GetProperty("Regressed").GetBoolean());
    }

    [Fact]
    public async Task Run_UnknownProjectConfigured_Throws()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await h.SeedAsync();
        Journal(h, Runs(h, "pre-tool", 200, 130, InWeek), Runs(h, "pre-tool", 200, 100, InBaseline));

        await Assert.ThrowsAsync<NotFoundException>(() => Job(h, project: "NOPE").RunAsync(null, Ct));
    }
}
