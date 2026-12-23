using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Domain;
using AgentsHub.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Quartz;

namespace AgentsHub.Memory.Tests;

public sealed class BackFlowTriggerTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Flip_RefusedWithoutAPeriodicRescan()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        h.RescanMissing = "no enabled job of kind memory-rescan is registered";
        var refused =
            await Assert.ThrowsAsync<RefusedException>(() =>
                h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None));
        Assert.Contains("no enabled job of kind memory-rescan", refused.Message, StringComparison.Ordinal);
        Assert.Equal(DirectoryState.Shadow, (await h.Directories.ListAsync(None)).Single().State);
        h.RescanMissing = null;
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
    }

    [Fact]
    public async Task ScheduledRescan_OnlyARegisteredEnabledJobThatRanRecently_Counts()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 7, 12, 0, 0, TimeSpan.Zero));
        var every = TimeSpan.FromMinutes(15);
        var jobs = new FakeJobs();

        static JobView Job(bool enabled = true, DateTimeOffset? last = null, string? outcome = "ok",
            string kind = MemoryRescanJob.JobKind)
        {
            return new JobView("memory-rescan", kind, "0 0/15 * * * ?", enabled, last, outcome, null);
        }

        Assert.Contains("Scheduling__Enabled=true", await new ScheduledRescan(null, every, time).MissingAsync(None),
            StringComparison.Ordinal);
        var rescan = new ScheduledRescan(jobs, every, time);
        Assert.Contains("no enabled job", await rescan.MissingAsync(None), StringComparison.Ordinal);
        jobs.Views = [Job(false, time.GetUtcNow())];
        Assert.Contains("no enabled job", await rescan.MissingAsync(None), StringComparison.Ordinal);
        jobs.Views = [Job(kind: "run-checks", last: time.GetUtcNow())];
        Assert.Contains("no enabled job", await rescan.MissingAsync(None), StringComparison.Ordinal);
        jobs.Views = [Job(last: null, outcome: null)];
        Assert.Contains("has not run", await rescan.MissingAsync(None), StringComparison.Ordinal);
        jobs.Views = [Job(last: time.GetUtcNow(), outcome: "failed: disk")];
        Assert.Contains("has not run", await rescan.MissingAsync(None), StringComparison.Ordinal);
        jobs.Views = [Job(last: time.GetUtcNow() - TimeSpan.FromMinutes(31))];
        Assert.Contains("has not run", await rescan.MissingAsync(None), StringComparison.Ordinal);
        jobs.Views = [Job(last: time.GetUtcNow() - TimeSpan.FromMinutes(29))];
        Assert.Null(await rescan.MissingAsync(None));
        jobs.IsRunning = false;
        var stopped = await rescan.MissingAsync(None);
        Assert.Contains("scheduler is not running", stopped, StringComparison.Ordinal);
        Assert.Contains("aghub install restart", stopped, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RescanJob_TakesInAnEditNoPingAnnounced()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await File.WriteAllTextAsync(h.PathOf("kettle.md"),
            BackFlowHost.Kettle.Replace("every month", "every second month", StringComparison.Ordinal), Ct);
        var outcome = await new MemoryRescanJob(h.BackFlow).RunAsync(null, None);
        Assert.Equal((true, "1 memory files taken in, 0 conflicts recorded"), (outcome.Ok, outcome.Detail));
        Assert.Equal("Descale the kettle every second month with citric acid.",
            (await h.FactsAsync("kettle.md"))[0].Text);
        Assert.Equal("0 0/15 * * * ?", MemoryRescanJob.Seed(15).Cron);
        Assert.True(CronExpression.IsValidExpression(MemoryRescanJob.Seed(59).Cron));
        Assert.Throws<ArgumentOutOfRangeException>(() => MemoryRescanJob.Seed(60));
    }

    [Fact]
    public async Task Ping_ForAFileBeingSavedByDeleteThenRename_WaitsForItToComeBack()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        var ids = (await h.FactsAsync("kettle.md")).Select(f => f.Id).ToList();
        var clock = new CountingClock(new DateTimeOffset(2026, 10, 7, 12, 0, 0, TimeSpan.Zero));
        var polling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        clock.SignalNextTimer(polling);
        using var flow = new BackFlowService(h.Db.Reader, h.Importer, h.Generator, h.Options.Configured,
            clock);
        File.Delete(h.PathOf("kettle.md"));
        var changed = flow.FileChangedAsync(h.PathOf("kettle.md"), ChangeContext.Hub, None);
        // the ping found the name empty and waits on its first poll: the file comes back within the grace
        try
        {
            await polling.Task.WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
        }
        catch (TimeoutException)
        {
            Assert.Fail("waited 10 s for the ping's first poll for the missing file: it did not wait for the file");
        }
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), BackFlowHost.Kettle, Ct);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        var r = await changed;
        Assert.Equal(0, r.Retired);
        Assert.Equal(ids, (await h.FactsAsync("kettle.md")).Select(f => f.Id));
    }

    [Fact]
    public async Task Ping_ForAFileThatStaysGone_TakesTheCardForGone_AfterTheWait()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        File.Delete(h.PathOf("kettle.md"));
        var r = await h.ChangedAsync("kettle.md");
        Assert.Equal(3, r.Retired);
        Assert.Empty(await h.ReadAsync(db => db.CardFacts.Where(x => !x.IsRemoved).ToListAsync(Ct)));
    }

    private sealed class FakeJobs : IHubJobs
    {
        public IReadOnlyList<JobView> Views { get; set; } = [];

        public Task<JobView> UpsertAsync(string name, string kind, string cron, string? argsJson, ChangeContext ctx,
            CancellationToken ct)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<JobView>> ListAsync(CancellationToken ct)
        {
            return Task.FromResult(Views);
        }

        public Task<JobOutcome> RunNowAsync(string name, ChangeContext ctx, CancellationToken ct)
        {
            throw new NotSupportedException();
        }

        public bool IsRunning { get; set; } = true;
    }
}