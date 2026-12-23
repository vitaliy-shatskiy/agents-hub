using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.Atlas;
using AgentsHub.Core;
using AgentsHub.Graph.Indexing;
using AgentsHub.Scheduling;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Changed cited files stale their facts, by the index job or the watchers; shadow files are never written.</summary>
public sealed class MemoryCoreFreshnessTests : MemoryCoreTestBase
{
    private static readonly TimeSpan WatchWithin = TestTimeouts.Hang;

    private static async Task<T> EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var last = default(T)!; // assigned by the first read below
        await Poll.UntilAsync(async () =>
        {
            last = await read();
            return done(last);
        }, "a read in the awaited state", WatchWithin, TestContext.Current.CancellationToken);
        return last;
    }

    private async Task<string> CitedFileAsync()
    {
        var cited = Path.Combine(Repo, "docs", "pipe-acl.md");
        Directory.CreateDirectory(Path.GetDirectoryName(cited)!);
        await File.WriteAllTextAsync(cited, "The pipe ACL, first version.\n", Ct);
        return cited;
    }

    [Fact]
    public async Task IndexJob_Seeded_ACitedFileChanged_ItsFactTurnsStale_FirstRunMarksNone()
    {
        var s = await StartAsync();
        var m = Memory(s);
        var cited = await CitedFileAsync();
        await m.FactAdd(
            new FactAddRequest { Envelope = Owner, Type = "project", Text = $"The pipe ACL is described in {cited}." },
            Call());
        await m.FactAdd(
            new FactAddRequest
            { Envelope = Owner, Type = "project", Text = "The pipe name comes from the machine config." }, Call());
        await Scheduler(s).StartAsync(Ct);
        var jobs = s.GetRequiredService<IHubJobs>();

        Assert.Contains(await jobs.ListAsync(Ct),
            j => (j.Name, j.Kind, j.Cron, j.Enabled) == ("index", "index", "0 5 * * * ?", true));
        var first = await jobs.RunNowAsync("index", ChangeContext.Owner, Ct);
        Assert.True(first.Ok, first.Detail);
        Assert.False((await ShowAsync(s, "F-1")).IsStale); // a first sighting is no change

        await File.WriteAllTextAsync(cited, "The pipe ACL, second and longer version.\n", Ct);
        var second = await jobs.RunNowAsync("index", ChangeContext.Owner, Ct);

        Assert.True(second.Ok, second.Detail);
        var stale = await ShowAsync(s, "F-1");
        Assert.True(stale.IsStale);
        Assert.Contains("pipe-acl.md changed", stale.StaleReason, StringComparison.OrdinalIgnoreCase);
        Assert.False((await ShowAsync(s, "F-2")).IsStale);

        // a deleted cited file is a change too
        await m.FactAdd(
            new FactAddRequest { Envelope = Owner, Type = "project", Text = $"The ACL notes live in {cited} as well." },
            Call());
        Assert.True((await jobs.RunNowAsync("index", ChangeContext.Owner, Ct)).Ok);
        File.Delete(cited);
        Assert.True((await jobs.RunNowAsync("index", ChangeContext.Owner, Ct)).Ok);
        Assert.Contains("pipe-acl.md gone", (await ShowAsync(s, "F-3")).StaleReason,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Watchers_ACitedRepoFileEdited_ItsFactTurnsStale_WithoutAJobRun()
    {
        var s = await StartAsync();
        var cited = await CitedFileAsync();
        await Memory(s)
            .FactAdd(
                new FactAddRequest
                { Envelope = Owner, Type = "project", Text = $"The pipe ACL is described in {cited}." }, Call());
        // the first sighting, as the start's catch-up records it
        await s.GetRequiredService<IIndexer>().IndexAsync(new IndexRequest([]), ChangeContext.Owner, Ct);
        var watchers = s.GetRequiredService<FreshnessWatchers>();
        await watchers.StartAsync(Ct);
        Assert.Contains(Repo, watchers.Watched, StringComparer.OrdinalIgnoreCase);

        await File.WriteAllTextAsync(cited, "The pipe ACL, edited while the hub watches.\n", Ct);

        var fact = await EventuallyAsync(() => ShowAsync(s, "F-1"), f => f.IsStale);
        Assert.True(fact.IsStale, "the repository watcher's batch did not mark the citing fact stale");
        Assert.Contains("pipe-acl.md changed", fact.StaleReason, StringComparison.OrdinalIgnoreCase);
    }

    // the watchers' stop must wait for a batch it cancelled, or the host closes the database under it
    [Fact]
    public async Task Watchers_Stop_ReturnsOnlyWhenTheRepositoryBatchItCancelledHasEnded()
    {
        var held = new HeldIndexer();
        var s = await StartAsync(configure: c => c.AddSingleton<IIndexer>(held));
        var watchers = s.GetRequiredService<FreshnessWatchers>();
        await watchers.StartAsync(Ct);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(Repo, "held.md"), "a note\n", Ct);
            await held.Running.Task.WaitAsync(WatchWithin, Ct);

            var stop = watchers.StopAsync(Ct);

            await held.Cancelled.Task.WaitAsync(WatchWithin, Ct);
            // the stop has come to its wait for the batch: one that does not wait returns from here without a yield
            await Poll.UntilAsync(() => watchers.BatchWaits > 0, "the stop's wait for the batch it cancelled", WatchWithin,
                Ct);
            var endedAtStop = stop.ContinueWith(_ => held.Ended, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            Assert.False(stop.IsCompleted, "the watchers' stop returned while the batch it cancelled still ran");
            held.Release.SetResult(true);
            Assert.True(await endedAtStop.WaitAsync(WatchWithin, Ct),
                "the watchers' stop returned before the batch it cancelled had ended");
        }
        finally
        {
            held.Release.TrySetResult(true);
        }
    }

    // a stop must not wait past the host's deadline for a batch that reads no token
    [Fact]
    public async Task Watchers_Stop_TheHostsStopDeadlineEndsTheWaitForABatchThatDoesNotEnd()
    {
        var held = new HeldIndexer();
        var s = await StartAsync(configure: c => c.AddSingleton<IIndexer>(held));
        var watchers = s.GetRequiredService<FreshnessWatchers>();
        await watchers.StartAsync(Ct);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(Repo, "held.md"), "a note\n", Ct);
            await held.Running.Task.WaitAsync(WatchWithin, Ct);
            using var deadline = new CancellationTokenSource();

            var stop = watchers.StopAsync(deadline.Token);
            await held.Cancelled.Task.WaitAsync(WatchWithin, Ct);
            await deadline.CancelAsync();

            await stop.WaitAsync(WatchWithin,
                Ct); // returns as its neighbours do (HubWarmup, a BackgroundService): the batch is left running
            Assert.False(held.Ended);
        }
        finally
        {
            held.Release.TrySetResult(true);
        }
    }

    [Fact]
    public async Task MemoryWatcher_AShadowDirectoryEdit_IsTakenIn_TheFileIsNeverWritten()
    {
        var s = await StartAsync();
        var m = Memory(s);
        await m.MemoryImport(new MemoryImportRequest { Envelope = Owner }, Call());
        var watchers = s.GetRequiredService<FreshnessWatchers>();
        await watchers.StartAsync(Ct);
        Assert.Contains(MemoryDir, watchers.Watched, StringComparer.OrdinalIgnoreCase);
        var card = Path.Combine(MemoryDir, "build-etiquette.md");

        await File.AppendAllTextAsync(card, "\nKeep the build log for a day.\n", Ct);
        var bytes = await File.ReadAllBytesAsync(card, Ct);
        var written = File.GetLastWriteTimeUtc(card);

        var list = await EventuallyAsync(
            () => m.FactList(new FactListRequest { Envelope = Owner, ProjectKey = "DM" }, Call()),
            l => l.Facts.Any(f => f.Text.Contains("build log", StringComparison.Ordinal)));
        Assert.Contains(list.Facts, f => f.Text.Contains("build log", StringComparison.Ordinal));
        // a quiet period more: any write the pass would make has happened
        await Task.Delay(FreshnessRegistrations.Quiet * 2, Ct);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(card, Ct));
        Assert.Equal(written, File.GetLastWriteTimeUtc(card));
        Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM mem_GeneratedFile"));
    }

    [Fact]
    public async Task MissingTrees_NeverFailTheStart_TheIndexJobNamesThem()
    {
        var gone = Path.Combine(Root, "not-there");
        var s = await StartAsync(extra: new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Memory:Roots:1:Path"] = Path.Combine(gone, "memory"),
            ["Memory:Roots:1:Org"] = "Personal",
            ["Memory:Roots:1:RepoPath"] = Path.Combine(gone, "repo")
        });
        var watchers = s.GetRequiredService<FreshnessWatchers>();

        await watchers.StartAsync(Ct);
        await Scheduler(s).StartAsync(Ct);
        var outcome = await s.GetRequiredService<IHubJobs>().RunNowAsync("index", ChangeContext.Owner, Ct);

        Assert.Equal([Repo, MemoryDir], watchers.Watched);
        Assert.True(outcome.Ok, outcome.Detail);
        Assert.Contains("not walked (not there now)", outcome.Detail, StringComparison.Ordinal);
        Assert.Contains(Path.Combine(gone, "repo"), outcome.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Watchers_ARepoTheHubCannotRead_IsInformationNoRead_AMissingOneWarnsNotThere()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("deny entries are Windows access lists");
            return;
        }

        // the hub's account reads neither the repository nor its parent, or only the parent; the third is not there at all
        var locked = Path.Combine(Root, "locked");
        var hidden = Path.Combine(locked, "repo");
        var closed = Path.Combine(Root, "closed-repo");
        var gone = Path.Combine(Root, "not-there", "repo");
        Directory.CreateDirectory(hidden);
        Directory.CreateDirectory(closed);
        using var logs = new LogCapture();
        var s = await StartAsync(extra: new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Memory:Roots:1:Path"] = MemoryDir,
            ["Memory:Roots:1:Org"] = "Personal",
            ["Memory:Roots:1:RepoPath"] = hidden,
            ["Memory:Roots:2:Path"] = MemoryDir,
            ["Memory:Roots:2:Org"] = "Personal",
            ["Memory:Roots:2:RepoPath"] = closed,
            ["Memory:Roots:3:Path"] = MemoryDir,
            ["Memory:Roots:3:Org"] = "Personal",
            ["Memory:Roots:3:RepoPath"] = gone
        },
            configure: c => c.AddLogging(b => b.AddProvider(logs)));
        var watchers = s.GetRequiredService<FreshnessWatchers>();
        using var identity = WindowsIdentity.GetCurrent();
        var me = identity.User!;
        const FileSystemRights NoList = FileSystemRights.ListDirectory;
        const FileSystemRights NoLook = FileSystemRights.ListDirectory | FileSystemRights.ReadAttributes;
        SetDeny(locked, me, NoList, true);
        SetDeny(hidden, me, NoLook, true);
        SetDeny(closed, me, NoList, true);
        try
        {
            await watchers.StartAsync(Ct);
        }
        finally
        {
            SetDeny(closed, me, NoList, false);
            SetDeny(hidden, me, NoLook, false);
            SetDeny(locked, me, NoList, false);
        }

        var said = logs.Entries.Where(e => e.Category.EndsWith(nameof(FreshnessWatchers), StringComparison.Ordinal))
            .Select(e => (e.Level, e.Message)).ToList();
        // by design the hub's account reads no repository: a refusal is information, never a warning at every start
        const string Refused =
            "the hub's account has no read on repositories (operations.md: the hub reads no repository); the index and memory-rescan jobs catch up";
        Assert.Contains((LogLevel.Information, $"not watched: {hidden}: {Refused}"), said);
        Assert.Contains((LogLevel.Information, $"not watched: {closed}: {Refused}"), said);
        Assert.Contains(
            (LogLevel.Warning, $"not watched: {gone}: not there; the index and memory-rescan jobs catch up"), said);
        Assert.Equal([Repo, MemoryDir], watchers.Watched);
    }

    [SupportedOSPlatform("windows")]
    private static void SetDeny(string dir, SecurityIdentifier who, FileSystemRights rights, bool add)
    {
        var info = new DirectoryInfo(dir);
        var acl = info.GetAccessControl();
        var rule = new FileSystemAccessRule(who, rights, AccessControlType.Deny);
        if (add)
            acl.AddAccessRule(rule);
        else
            acl.RemoveAccessRuleSpecific(rule);
        info.SetAccessControl(acl);
    }

    [Fact]
    public async Task AtlasSources_FromTheLandscapeConfig_TheHubsIndexerTakesTheirCatalogs()
    {
        var skills = Path.Combine(Root, "home", "skills");
        Directory.CreateDirectory(Path.Combine(skills, "brew-tea"));
        await File.WriteAllTextAsync(Path.Combine(skills, "brew-tea", "SKILL.md"),
            "---\nname: brew-tea\ndescription: Brews tea\n---\n\nSteep for three minutes.\n", Ct);
        var landscape = Path.Combine(Root, "home", "landscape.config.local.json");
        await File.WriteAllTextAsync(landscape,
            "{ \"project\": false, \"sources\": { \"skills\": { \"dirs\": [ { \"path\": \"skills\" } ], \"plugins\": false } } }",
            Ct);
        var s = await StartAsync(extra: new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Atlas:LandscapeConfig"] = landscape,
            ["Atlas:HarnessOrg"] = "Personal",
            ["Atlas:Home"] = Path.Combine(Root, "home")
        });

        var sources = await s.GetRequiredService<AtlasSourcesProvider>().GetAsync(Ct);
        Assert.NotNull(sources);
        var run = await new AtlasRefreshJob(s.GetRequiredService<IIndexer>(), sources).RunAsync(null, Ct);

        Assert.Contains(sources.Roots, r => string.Equals(r.Path, Repo, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(sources.Roots, r => string.Equals(r.Path, skills, StringComparison.OrdinalIgnoreCase));
        // the hub's one Indexer was built with the sources' snapshots: both catalogs taken, the skill read
        Assert.True(sources.Harness.IsRead && sources.Project.IsRead, run.Detail);
        Assert.DoesNotContain("never taken", run.Detail, StringComparison.Ordinal);
        Assert.DoesNotMatch("^0 files", run.Detail);
    }

    private async Task<ServiceProvider> StartWithLandscapeAsync(string harnessOrg, LogCapture? logs = null)
    {
        var home = Path.Combine(Root, "home");
        Directory.CreateDirectory(home);
        var landscape = Path.Combine(home, "landscape.config.local.json");
        await File.WriteAllTextAsync(landscape, "{ \"project\": false }", Ct);
        return await StartAsync(extra: new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Atlas:LandscapeConfig"] = landscape,
            ["Atlas:HarnessOrg"] = harnessOrg,
            ["Atlas:Home"] = home
        },
            configure: logs is null ? null : c => c.AddLogging(b => b.AddProvider(logs)));
    }

    [Fact]
    public async Task AtlasSources_ConfiguredLandscape_TheProviderBuildsThemAsyncWithTheHarnessOrgResolved()
    {
        var s = await StartWithLandscapeAsync("Personal");
        var personal = (await s.GetRequiredService<IUbtService>().OrgsAsync(Ct))
            .Single(o => string.Equals(o.Name, "Personal", StringComparison.Ordinal)).Id;
        var provider = s.GetRequiredService<AtlasSourcesProvider>();

        var sources = await provider.GetAsync(Ct);

        Assert.NotNull(sources);
        Assert.Equal(personal, sources.Options.HarnessOrgId);
        Assert.Contains(sources.Roots, r => string.Equals(r.Path, Repo, StringComparison.OrdinalIgnoreCase));
        Assert.Same(sources, await provider.GetAsync(Ct)); // built once, every later read takes the same sources
    }

    [Fact]
    public async Task AtlasSources_HarnessOrgNotInTheHub_NoneAndLogged_TheIndexerRunsWithoutThem()
    {
        using var logs = new LogCapture();
        var s = await StartWithLandscapeAsync("No Such Org", logs);

        var sources = await s.GetRequiredService<AtlasSourcesProvider>().GetAsync(Ct);
        var run = await s.GetRequiredService<IIndexer>().IndexAsync(new IndexRequest([]), ChangeContext.Owner, Ct);

        Assert.Null(sources);
        Assert.Contains(logs.Entries, e => e.Level == LogLevel.Warning &&
                                           e.Message.StartsWith("no Atlas sources from", StringComparison.Ordinal));
        Assert.Empty(run.Errors);
    }

    [Fact]
    public async Task Switches_TheIndexJobNeedsScheduling_TheIndexerAndWatchersNeedTheMemory()
    {
        var noScheduler = await StartAsync(extra: new Dictionary<string, string?>(StringComparer.Ordinal) { ["Scheduling:Enabled"] = "false" });
        Assert.NotNull(noScheduler.GetRequiredService<IIndexer>());
        // no Atlas:LandscapeConfig: no sources
        Assert.Null(await noScheduler.GetRequiredService<AtlasSourcesProvider>().GetAsync(Ct));
        Assert.Contains(noScheduler.GetServices<IHostedService>(), h => h is FreshnessWatchers);
        Assert.DoesNotContain(noScheduler.GetServices<IJobRunner>(), r => string.Equals(r.Kind, "index", StringComparison.Ordinal));
        await noScheduler.DisposeAsync();
        Provider = null;

        var off = await StartWithDefaultsAsync();
        Assert.Null(off.GetService<IIndexer>());
        Assert.Null(off.GetService<FreshnessWatchers>());
        Assert.DoesNotContain(off.GetServices<IHostedService>(), h => h is FreshnessWatchers);
    }

    /// <summary>The batch over <c>held.md</c> stays past its cancellation until the test releases it.</summary>
    private sealed class HeldIndexer : IIndexer
    {
        private bool _ended;

        public TaskCompletionSource<bool> Running { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Ended => Volatile.Read(ref _ended);

        public async Task<IndexRun> IndexAsync(IndexRequest request, ChangeContext ctx, CancellationToken ct)
        {
            if (request.Paths?.Any(p => p.EndsWith("held.md", StringComparison.OrdinalIgnoreCase)) is true)
            {
                Running.TrySetResult(true);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                }
                finally
                {
                    Cancelled.TrySetResult(true);
                    // after the cancellation on purpose: the test releases the run, its cancelled token does not
                    await Release.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
                    Volatile.Write(ref _ended, true);
                }
            }

            return new IndexRun(0, 0, 0, [], []);
        }
    }
}
