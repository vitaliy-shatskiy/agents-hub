using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Freshness;
using AgentsHub.Scheduling;
using AgentsHub.Sessions;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The memory configuration's refusals and defaults and the scheduler's start.</summary>
public sealed partial class MemoryCoreTests
{
    [Fact]
    public void MemoryConfig_BadPath_RefusesTheStart()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Memory:Roots:0:Path"] = "relative/memory", ["Memory:Roots:0:Org"] = "Personal"
        }).Build();
        Assert.Contains("is not a full path",
            Assert.Throws<InvalidOperationException>(() => MemoryConfig.From(config)).Message);
    }

    [Theory]
    [InlineData(null, 15)]
    [InlineData("5", 5)]
    public void MemoryConfig_RescanMinutes(string? value, int minutes)
    {
        Assert.Equal(minutes, MemoryConfig.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { ["Memory:RescanMinutes"] = value })
            .Build()).RescanMinutes);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("60")]
    [InlineData("2.5")]
    public void MemoryConfig_BadRescanMinutes_RefusesTheStart(string value)
    {
        Assert.Contains("Memory:RescanMinutes", Assert.Throws<InvalidOperationException>(() =>
                MemoryConfig.From(new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { ["Memory:RescanMinutes"] = value })
                    .Build()))
            .Message);
    }

    [Theory]
    [InlineData(null, 120)]
    [InlineData("60", 60)]
    [InlineData("1440", 1440)]
    public void MemoryConfig_CheckOverdueMinutes(string? value, int minutes)
    {
        Assert.Equal(minutes, MemoryConfig.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { ["Memory:CheckOverdueMinutes"] = value })
            .Build()).CheckOverdueMinutes);
    }

    [Theory]
    [InlineData("59")]
    [InlineData("1441")]
    [InlineData("90.5")]
    public void MemoryConfig_BadCheckOverdueMinutes_RefusesTheStart(string value)
    {
        Assert.Contains("Memory:CheckOverdueMinutes", Assert.Throws<InvalidOperationException>(() =>
            MemoryConfig.From(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { ["Memory:CheckOverdueMinutes"] = value })
                .Build())).Message);
    }

    [Theory]
    [InlineData(null, null, 1, 20)]
    [InlineData("0", "1", 0, 1)]
    [InlineData("3", "500", 3, 500)]
    public void MemoryConfig_Cascade(string? depth, string? cap, int expectedDepth, int expectedCap)
    {
        var config = MemoryConfig.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Memory:Cascade:Depth"] = depth, ["Memory:Cascade:Cap"] = cap
        }).Build());
        Assert.Equal((expectedDepth, expectedCap), (config.CascadeDepth, config.CascadeCap));
    }

    [Theory]
    [InlineData("Memory:Cascade:Depth", "4")]
    [InlineData("Memory:Cascade:Depth", "-1")]
    [InlineData("Memory:Cascade:Cap", "0")]
    [InlineData("Memory:Cascade:Cap", "501")]
    [InlineData("Memory:Cascade:Cap", "2.5")]
    public void MemoryConfig_BadCascade_RefusesTheStart(string key, string value)
    {
        Assert.Contains(key, Assert.Throws<InvalidOperationException>(() => MemoryConfig.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { [key] = value }).Build())).Message);
    }

    [Theory]
    [InlineData(null, 0.5)]
    [InlineData("0.55", 0.55)]
    [InlineData("1", 1.0)]
    public void MemoryConfig_PushMeaningThreshold(string? value, double threshold)
    {
        Assert.Equal(threshold, MemoryConfig.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { ["Memory:Push:MeaningThreshold"] = value })
            .Build()).PushMeaningThreshold);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1.01")]
    [InlineData("half")]
    public void MemoryConfig_BadPushMeaningThreshold_RefusesTheStart(string value)
    {
        Assert.Contains("Memory:Push:MeaningThreshold", Assert.Throws<InvalidOperationException>(() =>
            MemoryConfig.From(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { ["Memory:Push:MeaningThreshold"] = value })
                .Build())).Message);
    }

    [Theory]
    [InlineData(null, 30)]
    [InlineData("0", 0)]
    [InlineData("90", 90)]
    public void MemoryConfig_AgingSpreadDays(string? value, int days)
    {
        Assert.Equal(days, MemoryConfig.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { ["Memory:AgingSpreadDays"] = value })
            .Build()).AgingSpreadDays);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("91")]
    [InlineData("2.5")]
    [InlineData("month")]
    public void MemoryConfig_BadAgingSpreadDays_RefusesTheStart(string value)
    {
        Assert.Contains("Memory:AgingSpreadDays", Assert.Throws<InvalidOperationException>(() =>
                MemoryConfig.From(new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { ["Memory:AgingSpreadDays"] = value })
                    .Build()))
            .Message);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("7", 7)]
    public async Task FactShow_AgedSince_TakesTheConfiguredSpread(string spread, int days)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 7, 12, 0, 0, TimeSpan.Zero));
        var s = await StartAsync(
            extra: new Dictionary<string, string?>(StringComparer.Ordinal) { ["Memory:AgingDays"] = "1", ["Memory:AgingSpreadDays"] = spread },
            configure: c => c.AddSingleton<TimeProvider>(time));
        var m = Memory(s);
        var added = (await m.FactAdd(
            new FactAddRequest { Envelope = Owner, Type = "feedback", Text = "The boiler valve is the left one." },
            Call())).Fact;
        Assert.Equal("", added.CheckId);
        // the default spread would move this fact: a spread dropped on its way from the config shows
        Assert.True(FactAging.Spread(added.Id, 30) != FactAging.Spread(added.Id, days));
        var at = DateTimeOffset.FromUnixTimeMilliseconds(added.ValidFrom) + TimeSpan.FromDays(1)
                                                                          + FactAging.Spread(added.Id, days);
        time.Advance(TimeSpan.FromDays(40));
        var shown = (await m.FactShow(new FactShowRequest { Envelope = Owner, Fact = added.DisplayId }, Call())).Fact;
        Assert.Equal(at.ToUnixTimeMilliseconds(), shown.AgedSince);
    }

    [Fact]
    public async Task SchedulerStartThatThrows_IsLoggedOnce_TheHubServesTasks_AndTheFlipRefuses()
    {
        var s = await StartAsync();
        await s.GetRequiredService<IUbtService>()
            .CreateTaskAsync(new NewTask("DM", "Harden the pipe ACL"), ChangeContext.Owner, Ct);
        // the scheduler's table is gone: its start throws
        await s.GetRequiredService<HubWriter>().WriteAsync(ChangeContext.Owner, async (w, ct) =>
        {
            await using var cmd = w.Connection.CreateCommand();
            cmd.Transaction = w.Transaction;
            cmd.CommandText = "DROP TABLE sched_Job";
            return await cmd.ExecuteNonQueryAsync(ct);
        }, Ct);
        var log = new ErrorLog();
        var jobs = s.GetRequiredService<HubJobs>();

        await Scheduler(s).StartAsync(Ct); // the host's start goes on
        await new SchedulerService(jobs, HubJobs.DefaultSeeds, log).StartAsync(Ct);

        Assert.Equal(1, log.Errors);
        Assert.False(jobs.IsRunning);
        Assert.Contains("scheduler is not running", await s.GetRequiredService<IRescanSchedule>().MissingAsync(Ct),
            StringComparison.Ordinal);
        var hub = new HubGrpcService(s.GetRequiredService<IUbtService>(), s.GetRequiredService<ISessionService>(),
            s.GetRequiredService<QueueReplayer>());
        var tasks = await hub.List(new ListRequest { Envelope = Owner, ProjectKey = "DM" }, Call());
        Assert.Equal("Harden the pipe ACL", Assert.Single(tasks.Tasks).Title);
    }

    [Fact]
    public async Task Scheduler_KnowsTheMemoryRescanJob_ButNoFlipWithoutItRunning()
    {
        var s = await StartAsync();
        var jobs = s.GetRequiredService<IHubJobs>();
        var rescan = s.GetRequiredService<IRescanSchedule>();
        var seed = MemoryRescanJob.Seed(15);
        await jobs.UpsertAsync(seed.Name, seed.Kind, seed.Cron, null, ChangeContext.Owner, Ct);
        // registered and run by hand, the scheduler not started: nothing runs it again, so no flip
        Assert.True((await jobs.RunNowAsync(seed.Name, ChangeContext.Owner, Ct)).Ok);
        Assert.Contains("aghub install restart", await rescan.MissingAsync(Ct), StringComparison.Ordinal);
        // the running scheduler, and a run within twice the period
        await Scheduler(s).StartAsync(Ct);
        Assert.Null(await rescan.MissingAsync(Ct));
        await Scheduler(s).StopAsync(Ct);
        Assert.Contains("scheduler is not running", await rescan.MissingAsync(Ct), StringComparison.Ordinal);
    }

    private sealed class ErrorLog : ILogger<SchedulerService>
    {
        public int Errors { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
                Errors++;
        }
    }
}
