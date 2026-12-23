using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Memory.Push;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class FactAgingTests : IAsyncDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Hook = new("s-1", null, null, "hook", null);
    private static readonly TimeSpan Period = TimeSpan.FromDays(FactAging.DefaultUnusedDays);

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-aging-").FullName;
    private TempHubDb _db = null!;
    private GraphService _graph = null!;
    private string _home = "";
    private MemoryService _memory = null!;
    private long _personal;
    private FactPushService _push = null!;
    private int _source;
    private UbtService _ubt = null!;

    public async ValueTask DisposeAsync()
    {
        if (_db is not null)
            await _db.DisposeAsync();
        TempDirs.DeleteTree(_root);
    }

    private async Task StartAsync(TimeSpan? agingAfter = null, int agingSpreadDays = 0)
    {
        _db = await TempHubDb.CreateAsync(MemoryTestHost.WithGraph, null, MemoryTestHost.Derived);
        _ubt = new UbtService(_db.Writer, _db.Reader, _db.Time);
        _graph = new GraphService(_db.Writer, _db.Reader, _ubt);
        _memory = new MemoryService(_db.Writer, _db.Reader, _ubt, WorkTermMatcher.None, time: _db.Time, graph: _graph,
            agingAfter: agingAfter,
            agingSpreadDays: agingSpreadDays);
        _personal = await _ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, None);
        _home = Directory.CreateDirectory(Path.Combine(_root, "home")).FullName;
        await _ubt.CreateProjectAsync(_personal, "HOME", "Home", ChangeContext.Owner, None);
        await _ubt.AddRepoAsync("HOME", _home, ChangeContext.Owner, None);
        _push = new FactPushService(_db.Writer, _db.Reader, _memory, _graph, _ubt, null, _db.Time);
    }

    private Task<FactView> FactAsync(string text, DateTimeOffset? expiresAt = null)
    {
        return _memory.AddFactAsync(new NewFact(_personal, null, FactType.Feedback, text, ExpiresAt: expiresAt),
            ChangeContext.Owner, None);
    }

    private static NodeRef Node(FactView f)
    {
        return new NodeRef(NodeKinds.Fact, f.DisplayId);
    }

    private Task EdgeAsync(NodeRef from, string kind, NodeRef to)
    {
        return _graph.ReplaceEdgesAsync(_personal, "parser:test", $"/aging-{++_source}.md",
            [new EdgeDraft(from, kind, to)], ChangeContext.Hub, None,
            [new NodeDraft(from, from.Key), new NodeDraft(to, to.Key)]);
    }

    private Task CiteFileAsync(FactView f)
    {
        return EdgeAsync(Node(f), EdgeKinds.Cites,
            new NodeRef(NodeKinds.File, TextRefScan.NormalizePath(Path.Combine(_home, "a.cs"))!));
    }

    private async Task<string> LinkFromTaskAsync(FactView f)
    {
        var task = await _ubt.CreateTaskAsync(new NewTask("HOME", "Boiler"), ChangeContext.Owner, None);
        await EdgeAsync(new NodeRef(NodeKinds.Task, task.DisplayId), EdgeKinds.LinksTo, Node(f));
        return task.DisplayId;
    }

    private Task SetCheckAsync(long factId)
    {
        return _db.Writer.WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var f = await s.Db<MemoryDbContext>().Facts.SingleAsync(x => x.Id == factId, c);
            (f.CheckId, f.CheckArgs) = ("file-exists", "{\"path\":\"C:\\\\x\"}");
            await s.Db<MemoryDbContext>().SaveChangesAsync(c);
            return 0;
        }, None);
    }

    private async Task<List<long>> AgedAsync(params FactView[] facts)
    {
        return [.. (await _memory.AgedAsync([.. facts.Select(f => f.Id)], None)).Keys.Order()];
    }

    private async Task<FactUsage> UsageAsync(long factId)
    {
        return await _db.Reader.ReadAsync<MemoryDbContext, FactUsage>(
            (db, c) => db.FactUsages.AsNoTracking().SingleAsync(x => x.FactId == factId, c), None);
    }

    [Fact]
    public async Task UncitedFactWithNoCheck_AgesWhenUnusedForThePeriod_NotASecondEarlier()
    {
        await StartAsync();
        var f = await FactAsync("The boiler valve is the left one.");
        _db.Time.Advance(Period - TimeSpan.FromSeconds(1));
        Assert.Empty(await AgedAsync(f));
        _db.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal([f.Id], await AgedAsync(f));
        var after = await _memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.Null(after.ValidTo);
        Assert.False(after.IsStale);
    }

    [Fact]
    public async Task AgingDays_AreConfigurable()
    {
        await StartAsync(TimeSpan.FromDays(10));
        var f = await FactAsync("Short-lived truth.");
        _db.Time.Advance(TimeSpan.FromDays(10));
        Assert.Equal([f.Id], await AgedAsync(f));
    }

    [Fact]
    public async Task CitedFact_AndCheckedFact_NeverAge_ButTheirExpiryHolds()
    {
        await StartAsync();
        var cited = await FactAsync("a.cs holds the valve map.");
        var checkedFact = await FactAsync("The valve map file exists.");
        var plain = await FactAsync("Nothing backs this one.");
        await CiteFileAsync(cited);
        await SetCheckAsync(checkedFact.Id);
        await LinkFromTaskAsync(plain);
        _db.Time.Advance(Period * 3);
        Assert.Equal([plain.Id], await AgedAsync(cited, checkedFact, plain));

        var at = _db.Time.GetUtcNow() + TimeSpan.FromDays(1);
        foreach (var f in new[] { cited, checkedFact })
        {
            var now = await _memory.GetFactAsync(new FactRef(f.Id), None);
            await _memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(ExpiresAt: at), now.Revision,
                ChangeContext.Owner, None);
        }

        Assert.Equal([plain.Id], await AgedAsync(cited, checkedFact, plain));
        _db.Time.Advance(TimeSpan.FromDays(1));
        Assert.Equal([cited.Id, checkedFact.Id, plain.Id], (await AgedAsync(cited, checkedFact, plain)).Order());
    }

    [Fact]
    public async Task Expiry_SetOnAdd_ChangedAndClearedByUpdate_CarriedByAnEdit()
    {
        await StartAsync();
        var at = _db.Time.GetUtcNow() + TimeSpan.FromDays(3);
        var f = await FactAsync("The trial ends on Friday.", at);
        Assert.Equal(at, f.ExpiresAt);
        Assert.Empty(await AgedAsync(f));
        _db.Time.Advance(TimeSpan.FromDays(3));
        Assert.Equal([f.Id], await AgedAsync(f));

        var edited = await _memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch("The trial ends on Saturday."),
            f.Revision, ChangeContext.Owner, None);
        Assert.NotEqual(f.Id, edited.Id);
        Assert.Equal(at, edited.ExpiresAt);
        Assert.Equal([edited.Id], await AgedAsync(edited));

        var cleared = await _memory.UpdateFactAsync(new FactRef(edited.Id), new FactPatch(NoExpiry: true),
            edited.Revision, ChangeContext.Owner, None);
        Assert.Null(cleared.ExpiresAt);
        Assert.Empty(await AgedAsync(cleared));

        var later = _db.Time.GetUtcNow() + TimeSpan.FromDays(9);
        var moved = await _memory.UpdateFactAsync(new FactRef(edited.Id), new FactPatch(ExpiresAt: later),
            cleared.Revision, ChangeContext.Owner, None);
        Assert.Equal(later, moved.ExpiresAt);
        Assert.Equal(moved.Revision,
            (await _memory.UpdateFactAsync(new FactRef(edited.Id), new FactPatch(ExpiresAt: later), moved.Revision,
                ChangeContext.Owner, None)).Revision);
        await Assert.ThrowsAsync<RefusedException>(() =>
            _memory.UpdateFactAsync(new FactRef(edited.Id), new FactPatch(ExpiresAt: later, NoExpiry: true),
                moved.Revision, ChangeContext.Owner, None));
    }

    [Fact]
    public async Task RetiredOrStaleFacts_AreNotAged()
    {
        await StartAsync();
        var retired = await FactAsync("Gone.");
        var stale = await FactAsync("Already says check.");
        await _memory.RetireFactAsync(new FactRef(retired.Id), "test", ChangeContext.Owner, None);
        await _memory.MarkStaleAsync([stale.Id], "a reason", ChangeContext.Hub, None);
        _db.Time.Advance(Period * 2);
        Assert.Empty(await AgedAsync(retired, stale));
        Assert.Empty(await _memory.AgedAsync([], None));
    }

    [Fact]
    public async Task Push_ShowsAnAgedFactWithCheck_AndThatPushDoesNotRestartItsClock()
    {
        await StartAsync();
        var f = await FactAsync("The spare valve is in the shed.");
        var task = await LinkFromTaskAsync(f);

        PushQuery Ask(string session)
        {
            return new PushQuery(session, _home, [], [task], []);
        }

        _db.Time.Advance(TimeSpan.FromDays(30));
        var first = await _push.PushAsync(Ask("s1"), Hook, None);
        Assert.Contains("The spare valve is in the shed.", first.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("check: ", first.Text, StringComparison.Ordinal);
        var pushedAt = _db.Time.GetUtcNow();
        _db.Time.Advance(TimeSpan.FromDays(16));
        Assert.DoesNotContain("check: ", (await _push.PushAsync(Ask("s2"), Hook, None)).Text, StringComparison.Ordinal);

        _db.Time.Advance(Period);
        var aged = await _push.PushAsync(Ask("s3"), Hook, None);
        Assert.Equal([f.Id], aged.FactIds);
        Assert.Contains("check: The spare valve is in the shed.", aged.Text, StringComparison.Ordinal);
        Assert.Equal(pushedAt + TimeSpan.FromDays(16), (await UsageAsync(f.Id)).LastPushedAt);
        _db.Time.Advance(TimeSpan.FromDays(1));
        Assert.Contains("check: ", (await _push.PushAsync(Ask("s4"), Hook, None)).Text, StringComparison.Ordinal);

        Assert.Equal(1, await _push.UsedAsync("s4", [f.Id], Hook, None));
        Assert.DoesNotContain("check: ", (await _push.PushAsync(Ask("s5"), Hook, None)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AgedSince_IsTheEndOfTheUnusedPeriod_OrTheExpiry()
    {
        await StartAsync();
        var unused = await FactAsync("Nobody asked for this.");
        var expiry = _db.Time.GetUtcNow() + TimeSpan.FromDays(2);
        var expiring = await FactAsync("Valid for two days.", expiry);
        _db.Time.Advance(Period * 2);
        var aged = await _memory.AgedAsync([unused.Id, expiring.Id], None);
        Assert.Equal(unused.ValidFrom + Period, aged[unused.Id]);
        Assert.Equal(expiry, aged[expiring.Id]);
    }

    [Fact]
    public async Task StandingFact_NeverAgesByTheClock_ButItsExpiryHolds()
    {
        await StartAsync();
        var standing = await _memory.AddFactAsync(
            new NewFact(_personal, null, FactType.Feedback, "Answer in short sentences.", Kind: FactKinds.Standing),
            ChangeContext.Owner, None);
        var expiring = await _memory.AddFactAsync(new NewFact(_personal, null, FactType.Feedback,
            "Ask before a deploy this week.", Kind: FactKinds.Standing,
            ExpiresAt: _db.Time.GetUtcNow() + TimeSpan.FromDays(7)), ChangeContext.Owner, None);
        _db.Time.Advance(Period * 3);
        Assert.Equal([expiring.Id], await AgedAsync(standing, expiring));
    }

    [Fact]
    public async Task Merge_KeepsOnlyTheKeptFactsOwnExpiry()
    {
        await StartAsync();
        var keptPlain = await FactAsync("The shed is locked at night.");
        var droppedDated =
            await FactAsync("The shed gets locked at night.", _db.Time.GetUtcNow() + TimeSpan.FromDays(1));
        await _memory.MergeFactsAsync(new FactRef(keptPlain.Id), new FactRef(droppedDated.Id), ChangeContext.Owner,
            None);
        Assert.Null((await _memory.GetFactAsync(new FactRef(keptPlain.Id), None)).ExpiresAt);

        var own = _db.Time.GetUtcNow() + TimeSpan.FromDays(5);
        var keptDated = await FactAsync("The gate code changes monthly.", own);
        var droppedOther = await FactAsync("The gate code is changed every month.",
            _db.Time.GetUtcNow() + TimeSpan.FromDays(1));
        await _memory.MergeFactsAsync(new FactRef(keptDated.Id), new FactRef(droppedOther.Id), ChangeContext.Owner,
            None);
        Assert.Equal(own, (await _memory.GetFactAsync(new FactRef(keptDated.Id), None)).ExpiresAt);
    }

    [Fact]
    public async Task ListAged_OnlyAgedFacts_ByIdPaged_WithAgedSince_ExactRemaining()
    {
        await StartAsync();
        var a = await FactAsync("First old one.");
        var cited = await FactAsync("Cited, never ages.");
        var b = await FactAsync("Second old one.");
        var stale = await FactAsync("Stale, says check already.");
        var c = await FactAsync("Third old one.");
        await CiteFileAsync(cited);
        await _memory.MarkStaleAsync([stale.Id], "a reason", ChangeContext.Hub, None);
        _db.Time.Advance(Period);
        var fresh = await FactAsync("Too new to age.");

        var first = await _memory.ListFactsAsync(
            new FactQuery(OrgScope.Organisation(_personal), Limit: 2, AgedOnly: true), None);
        Assert.Equal([a.Id, b.Id], first.Facts.Select(f => f.Id));
        Assert.Equal(1, first.Remaining);
        Assert.Equal(a.ValidFrom + Period, first.Facts[0].AgedSince);
        var next = await _memory.ListFactsAsync(
            new FactQuery(OrgScope.Organisation(_personal), Limit: 2, AfterId: b.Id, AgedOnly: true), None);
        Assert.Equal([c.Id], next.Facts.Select(f => f.Id));
        Assert.Equal(0, next.Remaining);
        Assert.DoesNotContain(fresh.Id, next.Facts.Select(f => f.Id));
        var all = await _memory.ListFactsAsync(new FactQuery(OrgScope.Organisation(_personal)), None);
        Assert.Equal(6, all.Facts.Count);
        Assert.All(all.Facts, f => Assert.Null(f.AgedSince));
    }

    [Fact]
    public async Task Pack_ShowsAnAgedFactWithCheck_AndDoesNotRestartItsClock()
    {
        await StartAsync();
        var aged = await FactAsync("The spare valve is in the shed.");
        var current = await FactAsync("The shed key hangs by the door.");
        _db.Time.Advance(Period);
        await _memory.MarkVerifiedAsync(current.Id, _db.Time.GetUtcNow(), ChangeContext.Owner, None);

        var pack = await _push.PackAsync(
            new PackQuery(_home, [], [], [aged.Id, current.Id], [], 2000) { SessionKey = "agent-1" }, None);
        Assert.Contains("check: The spare valve is in the shed.", pack.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("check: The shed key", pack.Text, StringComparison.Ordinal);
        Assert.True(_push.Delivered("agent-1", pack.PushId));
        Assert.Equal(2, await _push.RecordAsync("agent-1", pack.PushId, Hook, None));
        Assert.Null((await UsageAsync(aged.Id)).LastPushedAt);
        Assert.Equal(_db.Time.GetUtcNow(), (await UsageAsync(current.Id)).LastPushedAt);
    }

    [Fact]
    public void Spread_IsAFixedFunctionOfTheFactId_TheSameInEveryProcess()
    {
        // an independent reference's values (the SplitMix64 finalizer of the id, mod spread + 1): a per-process hash misses them
        foreach (var (id, days, expected) in new[]
                 {
                     (1, 30, 20), (2, 30, 26), (3, 30, 13), (8, 30, 11), (1000, 30, 18), (6388, 30, 23),
                     (1L << 40, 30, 1), (1, 90, 58), (6388, 90, 69), (3, 1, 1)
                 })
            Assert.Equal(TimeSpan.FromDays(expected), FactAging.Spread(id, days));
        Assert.Equal(TimeSpan.Zero, FactAging.Spread(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => FactAging.Spread(1, -1));
    }

    [Fact]
    public void Spread_FillsEveryDayOfTheRange_InEvenPortions()
    {
        var perDay = new int[31];
        for (long id = 1; id <= 31_000; id++)
        {
            var spread = FactAging.Spread(id, 30);
            Assert.Equal(0, spread.Ticks % TimeSpan.TicksPerDay);
            perDay[(int)spread.TotalDays]++;
        }

        // about 1000 a day; a binomial count leaves this band about once in a million runs
        Assert.All(perDay, n => Assert.InRange(n, 850, 1150));
    }

    private async Task<FactView> SpreadFactAsync(string text, DateTimeOffset? expiresAt = null)
    {
        for (var i = 0; ; i++)
        {
            var f = await FactAsync($"{text} ({i})", expiresAt);
            if (FactAging.Spread(f.Id, 30) > TimeSpan.Zero)
                return f;
        }
    }

    [Fact]
    public async Task Spread_DelaysEachFactsBoundary_ByItsOwnDays_NotASecondEarlier()
    {
        await StartAsync(agingSpreadDays: 30);
        var facts = new List<FactView>();
        for (var i = 0; i < 6; i++)
            facts.Add(await FactAsync($"Unused fact {i}."));
        var due = facts.Select(f => (Fact: f, At: f.ValidFrom + Period + FactAging.Spread(f.Id, 30))).OrderBy(x => x.At)
            .ToList();
        Assert.True(due.Select(x => x.At).Distinct().Count() > 2);
        Assert.Contains(due, x => x.At > x.Fact.ValidFrom + Period);
        foreach (var (f, at) in due)
        {
            if (_db.Time.GetUtcNow() < at - TimeSpan.FromSeconds(1))
            {
                _db.Time.Advance(at - TimeSpan.FromSeconds(1) - _db.Time.GetUtcNow());
                Assert.Empty(await AgedAsync(f));
            }

            if (_db.Time.GetUtcNow() < at)
                _db.Time.Advance(at - _db.Time.GetUtcNow());
            var aged = await _memory.AgedAsync([f.Id], None);
            Assert.Equal(at, aged[f.Id]);
        }
    }

    [Fact]
    public async Task Spread_NeverMovesTheExpiry()
    {
        await StartAsync(agingSpreadDays: 30);
        var expiry = _db.Time.GetUtcNow() + TimeSpan.FromDays(2);
        var f = await SpreadFactAsync("Valid for two days.", expiry);
        _db.Time.Advance(expiry - TimeSpan.FromSeconds(1) - _db.Time.GetUtcNow());
        Assert.Empty(await AgedAsync(f));
        _db.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(expiry, (await _memory.AgedAsync([f.Id], None))[f.Id]);
        _db.Time.Advance(Period + TimeSpan.FromDays(31));
        Assert.Equal(expiry, (await _memory.AgedAsync([f.Id], None))[f.Id]);
    }

    [Fact]
    public async Task SpreadZero_IsTheUnspreadPeriod()
    {
        await StartAsync(agingSpreadDays: 0);
        var f = await SpreadFactAsync("Nobody asked for this.");
        _db.Time.Advance(f.ValidFrom + Period - TimeSpan.FromSeconds(1) - _db.Time.GetUtcNow());
        Assert.Empty(await AgedAsync(f));
        _db.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(f.ValidFrom + Period, (await _memory.AgedAsync([f.Id], None))[f.Id]);
    }

    [Fact]
    public async Task SpreadAgedSince_IsTheSameOnEveryCall_InTheList_AndAfterARestart()
    {
        await StartAsync(agingSpreadDays: 30);
        var f = await SpreadFactAsync("The shed key hangs by the door.");
        _db.Time.Advance(Period + TimeSpan.FromDays(31));
        var since = (await _memory.AgedAsync([f.Id], None))[f.Id];
        Assert.Equal(f.ValidFrom + Period + FactAging.Spread(f.Id, 30), since);
        Assert.Equal(since, (await _memory.AgedAsync([f.Id], None))[f.Id]);
        var listed =
            await _memory.ListFactsAsync(new FactQuery(OrgScope.Organisation(_personal), AgedOnly: true), None);
        Assert.Equal(since, listed.Facts.Single(x => x.Id == f.Id).AgedSince);
        var restarted = new MemoryService(_db.Writer, _db.Reader, _ubt, WorkTermMatcher.None, time: _db.Time,
            graph: _graph);
        Assert.Equal(30, FactAging.DefaultSpreadDays);
        Assert.Equal(since, (await restarted.AgedAsync([f.Id], None))[f.Id]);
    }

    [Fact]
    public async Task OwnerVerification_RestartsTheClock()
    {
        await StartAsync();
        var f = await FactAsync("The shed key hangs by the door.");
        _db.Time.Advance(Period);
        Assert.Equal([f.Id], await AgedAsync(f));
        await _memory.MarkVerifiedAsync(f.Id, _db.Time.GetUtcNow(), ChangeContext.Owner, None);
        Assert.Empty(await AgedAsync(f));
    }
}