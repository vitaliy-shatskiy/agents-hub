using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The task-link mirror reconciles at start and after every committed link row.</summary>
public sealed class TaskLinkMirrorServiceTests
{
    private static readonly string[] GraphOn = ["--Graph:Enabled=true"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NodeRef T(string id)
    {
        return new NodeRef(NodeKinds.Task, id);
    }

    private static IGraphService Graph(LiveHubFixture hub)
    {
        return hub.App.Services.GetRequiredService<IGraphService>();
    }

    private static async Task<bool> HasEdgeAsync(LiveHubFixture hub, string from, string to)
    {
        if (await Graph(hub).NodeAsync(T(from), Ct) is null)
            return false;
        var page = await Graph(hub).NodeEdgesAsync(T(from),
            [.. (await TaskHub.Ubt(hub).OrgsAsync(Ct)).Select(o => o.Id)], null, 200, Ct);
        return page.Edges.Any(e => string.Equals(e.Edge.Origin, TaskLinkMirror.Origin, StringComparison.Ordinal) && string.Equals(e.Other.Ref.Key, to, StringComparison.Ordinal));
    }

    /// <summary>Moves the clock one debounce per look, as the mirror waits it out on that clock.</summary>
    private static Task EdgeWithinAsync(LiveHubFixture hub, string from, string to, TimeSpan within)
    {
        return Poll.UntilAsync(async () =>
        {
            if (await HasEdgeAsync(hub, from, to))
                return true;
            hub.Time.Advance(TaskLinkMirrorService.Debounce);
            return false;
        }, $"the mirrored edge {from} -> {to}", within, Ct);
    }

    [Fact]
    public async Task LinkAdded_EdgeInGraphWithin3s()
    {
        await using var dev = await TaskHub.StartAsync(args: GraphOn);
        await TaskHub.ManyAsync(dev, 2);
        Assert.False(await HasEdgeAsync(dev, "DM-1", "DM-2"));

        await TaskHub.Ubt(dev).AddLinkAsync(TaskRef.Parse("DM-1"), TaskRef.Parse("DM-2"), LinkTypes.Blocks,
            ChangeContext.Owner, Ct);

        await EdgeWithinAsync(dev, "DM-1", "DM-2", TimeSpan.FromSeconds(3));
    }

    /// <summary>
    ///     The mirror's only timer armed and not fired: it arms the next only after its look at the previous batch ended.
    /// </summary>
    private static Task DebounceArmedAsync(CountingClock clock, string after)
    {
        return Poll.UntilAsync(() => clock.Armed > clock.Fired, $"the mirror's debounce after {after}",
            TestTimeouts.Hang, Ct);
    }

    [Fact]
    public async Task Idle_NoReconcile()
    {
        SpyGraph? spy = null;
        var clock = new CountingClock(DateTimeOffset.UtcNow);
        await using var dev = await TaskHub.StartAsync(b =>
        {
            b.Services.AddSingleton(s =>
            {
                spy = SpyGraph.Over(s.GetRequiredService<IGraphService>());
                return new TaskLinkMirror(spy.Graph, s.GetRequiredService<IUbtService>());
            });
            b.Services.AddSingleton(s => new TaskLinkMirrorService(s.GetRequiredService<HubWriter>(),
                s.GetRequiredService<HubReader>(), s.GetRequiredService<TaskLinkMirror>(), clock,
                s.GetRequiredService<ILogger<TaskLinkMirrorService>>()));
        }, GraphOn);
        // the start-up reconcile has ended, or it could already take the link below and leave no second run to count
        await Poll.UntilAsync(() => spy?.Reconciles >= 1, "the start-up reconcile", TestTimeouts.Hang, Ct);
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 2);
        await ubt.AddLinkAsync(TaskRef.Parse("DM-1"), TaskRef.Parse("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, Ct);
        // each debounce is advanced as it comes until the link's reconcile has written the edge; the pending state is read
        // before the edge, so the debounce of the reconcile's own write (armed after the edge) is never advanced here
        await Poll.UntilAsync(async () =>
        {
            var pending = clock.Armed > clock.Fired;
            if (await HasEdgeAsync(dev, "DM-1", "DM-2"))
                return true;
            if (pending)
                clock.Advance(TaskLinkMirrorService.Debounce);
            return false;
        }, "the mirrored edge DM-1 -> DM-2", TestTimeouts.Hang, Ct);
        // the reconcile's own write wakes the mirror: that debounce armed = the reconcile has ended
        await DebounceArmedAsync(clock, "the reconcile's own write");
        var (seq, reconciles) = (dev.Scalar("SELECT max(Seq) FROM log_Change"), spy!.Reconciles);
        Assert.True(reconciles >= 2); // positive control: the start-up run and the link's
        clock.Advance(TaskLinkMirrorService.Debounce);

        // committed writes without a link row: the mirror looks and does no link work
        await ubt.CreateTaskAsync(new NewTask("DM", "no link here"), ChangeContext.Owner, Ct);
        await ubt.AddNoteAsync(TaskRef.Parse("DM-1"), "a note", ChangeContext.Owner, Ct);
        await DebounceArmedAsync(clock, "the writes without a link row");
        clock.Advance(TaskLinkMirrorService.Debounce);
        // a marker write: its debounce is armed only once the look at the writes above has ended
        await ubt.AddNoteAsync(TaskRef.Parse("DM-2"), "a marker", ChangeContext.Owner, Ct);
        await DebounceArmedAsync(clock, "the marker write");

        Assert.Equal(reconciles, spy.Reconciles);
        Assert.True(dev.Scalar("SELECT max(Seq) FROM log_Change") > seq);
        Assert.Equal(0,
            dev.Scalar("SELECT count(*) FROM log_Change WHERE Seq > $s AND Entity LIKE 'graph-%'", ("$s", seq)));
        Assert.Equal(1,
            dev.Scalar("SELECT count(*) FROM graph_Edge WHERE Origin = $o AND IsRemoved = 0",
                ("$o", TaskLinkMirror.Origin)));
    }

    [Fact]
    public async Task HandlerFailure_LoggedHubKeepsRunning()
    {
        using var logs = new LogCapture();
        SpyGraph? spy = null;
        await using var dev = await TaskHub.StartAsync(b =>
        {
            b.Logging.AddProvider(logs);
            b.Services.AddSingleton(s =>
            {
                spy = SpyGraph.Over(s.GetRequiredService<IGraphService>());
                return new TaskLinkMirror(spy.Graph, s.GetRequiredService<IUbtService>());
            });
        }, GraphOn);
        await TaskHub.ManyAsync(dev, 3);
        spy!.Fail = true;

        await TaskHub.Ubt(dev).AddLinkAsync(TaskRef.Parse("DM-1"), TaskRef.Parse("DM-2"), LinkTypes.Blocks,
            ChangeContext.Owner, Ct);

        await Poll.UntilAsync(() =>
        {
            if (Logged())
                return true;
            dev.Time.Advance(TaskLinkMirrorService.Debounce); // the mirror's debounce runs on the hub's clock
            return false;
        }, "the mirror's failure in the log", TestTimeouts.Hang, Ct);
        Assert.False(await HasEdgeAsync(dev, "DM-1", "DM-2"));
        // the hub keeps running and answers
        Assert.False(dev.App.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping
            .IsCancellationRequested);
        Assert.Equal(3, (await TaskHub.Ubt(dev).ListAsync(new TaskQuery("DM", null, null), Ct)).Count);
        // and the next link change reconciles everything again
        spy.Fail = false;
        await TaskHub.Ubt(dev).AddLinkAsync(TaskRef.Parse("DM-2"), TaskRef.Parse("DM-3"), LinkTypes.Blocks,
            ChangeContext.Owner, Ct);
        await EdgeWithinAsync(dev, "DM-2", "DM-3", TimeSpan.FromSeconds(3));
        Assert.True(await HasEdgeAsync(dev, "DM-1", "DM-2"));

        bool Logged()
        {
            return logs.Entries.Any(e =>
                e.Level == LogLevel.Error && string.Equals(e.Category, typeof(TaskLinkMirrorService).FullName, StringComparison.Ordinal));
        }
    }
}
