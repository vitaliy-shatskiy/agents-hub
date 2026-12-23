using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using static AgentsHub.Sessions.Tests.SessionTestHost;

namespace AgentsHub.Sessions.Tests;

public sealed class CapsuleFactTests : IAsyncDisposable
{
    private static readonly string Repo = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "aghub-capsule-facts"));

    private static readonly string
        OtherRepo = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "aghub-capsule-other"));

    private static readonly string AcmeRepo = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "aghub-capsule-acme"));

    private TempHubDb _db = null!;
    private MemoryService _memory = null!;
    private long _org, _work, _cs, _other, _acme;
    private SessionService _sessions = null!;
    private UbtService _ubt = null!;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        if (_db is not null)
            await _db.DisposeAsync();
    }

    private async Task StartAsync(IReadOnlyDictionary<string, string>? workTerms = null)
    {
        _db = await MemoryCapsuleHub.CreateAsync();

        _ubt = new UbtService(_db.Writer, _db.Reader, _db.Time);
        _memory = new MemoryService(_db.Writer, _db.Reader, _ubt,
            workTerms is null ? WorkTermMatcher.None : new WorkTermMatcher(workTerms), time: _db.Time);
        _sessions = new SessionService(_db.Writer, _db.Reader, _ubt, _db.Time, _memory,
            reasons: (_, _) => Task.FromResult<Func<string?, string?>>(r => r));
        _org = await _ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, Ct);
        _work = await _ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, Ct);
        _cs = (await _ubt.CreateProjectAsync(_org, "DM", "Demo Project", ChangeContext.Owner, Ct)).Id;
        _other = (await _ubt.CreateProjectAsync(_org, "OT", "Other", ChangeContext.Owner, Ct)).Id;
        _acme = (await _ubt.CreateProjectAsync(_work, "AC", "Acme", ChangeContext.Owner, Ct)).Id;
        await _ubt.AddRepoAsync("DM", Repo, ChangeContext.Owner, Ct);
        await _ubt.AddRepoAsync("OT", OtherRepo, ChangeContext.Owner, Ct);
        await _ubt.AddRepoAsync("AC", AcmeRepo, ChangeContext.Owner, Ct);
    }

    private async Task<long> MarkAsync()
    {
        return await _db.ScalarAsync("SELECT LastSeenSeq FROM sess_CapsuleMark WHERE ProjectId = $p", ("$p", _cs));
    }

    private static List<string> Ids(string text)
    {
        return [.. Rows(text, "changed").Select(r => r.Split(',')[0])];
    }

    private Task<FactView> FactAsync(string text, long? project, long? org = null, ChangeContext? by = null)
    {
        return _memory.AddFactAsync(new NewFact(org ?? _org, project, FactType.Feedback, text),
            by ?? ChangeContext.Owner, Ct);
    }

    private async Task<string> DeliverAsync(string session = S1)
    {
        var capsule = await _sessions.StartAsync(At(session, Repo), Agent(session), Ct);
        await _sessions.AckCapsuleAsync(Repo, capsule.LastSeq, Agent(session), Ct);
        return capsule.Text;
    }

    private async Task<string> PeekAsync()
    {
        return (await _sessions.PeekAsync(At(S1, Repo), Ct)).Text;
    }

    [Fact]
    public async Task StaleFact_NoReasonRedaction_SaysNoReason()
    {
        await StartAsync();
        var fact = await FactAsync("The cache key includes the locale.", _cs);
        await _memory.MarkStaleAsync([fact.Id], "C:/hidden/secret-card.md changed", ChangeContext.Hub, Ct);
        var bare = new SessionService(_db.Writer, _db.Reader, _ubt, _db.Time, _memory);

        var text = (await bare.PeekAsync(At(S1, Repo), Ct)).Text;

        Assert.Contains($"{fact.DisplayId},fact stale,hub", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-card", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaleFact_InChanged_WithReason()
    {
        await StartAsync();
        var fact = await FactAsync("The cache key includes the locale.", _cs, by: Agent(S2));
        var first = Rows(await DeliverAsync(), "changed");
        Assert.Equal([$"{fact.DisplayId},new fact,\"s:{S2[..8]}\""], first);

        await _memory.MarkStaleAsync([fact.Id], "src/cache.cs changed", ChangeContext.Hub, Ct);
        Assert.Equal([$"{fact.DisplayId},\"fact stale: src/cache.cs changed\",hub"],
            Rows(await DeliverAsync(), "changed"));

        var next = await _memory.UpdateFactAsync(new FactRef(fact.Id),
            new FactPatch("The cache key includes locale and tenant."),
            (await _memory.GetFactAsync(new FactRef(fact.Id), Ct)).Revision, ChangeContext.Owner, Ct);
        Assert.Equal([$"{next.DisplayId},fact edited,owner"], Rows(await DeliverAsync(), "changed"));

        await _memory.MarkStaleAsync([next.Id], "again", ChangeContext.Hub, Ct);
        await DeliverAsync();
        await _memory.MarkVerifiedAsync(next.Id, _db.Time.GetUtcNow(), ChangeContext.Owner, Ct);
        Assert.Empty(Rows(await DeliverAsync(), "changed"));
        await _memory.RetireFactAsync(new FactRef(next.Id), "the cache is gone", ChangeContext.Owner, Ct);
        Assert.Equal([$"{next.DisplayId},fact retired,owner"], Rows(await DeliverAsync(), "changed"));
        var after = await PeekAsync();
        Assert.True(Rows(after, "changed").Count == 0, after);
    }

    [Fact]
    public async Task FactOfOtherProject_NotShown()
    {
        await StartAsync();
        var mine = await FactAsync("DM builds with warnings as errors.", _cs);
        var orgWide =
            await FactAsync("I keep commits small.", null);
        await FactAsync("OT deploys on Fridays.", _other);
        await FactAsync("Acme uses a VPN.", null, _work);
        await FactAsync("AC tickets need a link.", _acme, _work);
        var ids = Rows(await DeliverAsync(), "changed").Select(r => r.Split(',')[0]).ToList();
        Assert.Equal([orgWide.DisplayId, mine.DisplayId], ids);
        var other = await _sessions.StartAsync(At(S2, OtherRepo), Agent(S2), Ct);
        Assert.DoesNotContain(Rows(other.Text, "changed"),
            r => r.StartsWith(mine.DisplayId + ",", StringComparison.Ordinal));
        Assert.Contains(Rows(other.Text, "changed"),
            r => r.StartsWith(orgWide.DisplayId + ",", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SectionOrder_Unchanged()
    {
        await StartAsync();
        await _ubt.CreateTaskAsync(new NewTask("DM", "t1", Priority: Priority.P1, Acceptance: "AC1"),
            ChangeContext.Owner, Ct);
        var fact = await FactAsync("A fact between tasks.", _cs);
        await _ubt.CreateTaskAsync(new NewTask("DM", "t2"), ChangeContext.Owner, Ct);
        await _ubt.ClaimAsync(TaskRef.Parse("DM-2"), false, Agent(S1), Ct);
        var text = (await _sessions.StartAsync(
            new CapsuleRequest(S1, Repo, [new WorktreeInfo(Path.Combine(Repo, "wt-1"), "fix/1")]), Agent(S1), Ct)).Text;
        var order = new[] { "capsule:", "changed[", "mine[", "ready[", "worktrees[1]", "pointers:" }
            .Select(s => text.IndexOf(s, StringComparison.Ordinal)).ToList();
        Assert.All(order, i => Assert.True(i >= 0, text));
        Assert.Equal(order.Order(), order);
        Assert.Equal(["DM-2", fact.DisplayId, "DM-1"], Rows(text, "changed").Select(r => r.Split(',')[0]),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task Budget_HoldsWithFactRows()
    {
        await StartAsync();
        for (var i = 0; i < 30; i++)
        {
            await _ubt.CreateTaskAsync(new NewTask("DM", $"task {i:D2} " + new string('t', 180)), ChangeContext.Owner,
                Ct);
            await FactAsync($"Fact {i:D2} " + new string('f', 150), _cs);
        }

        for (var i = 1; i <= 10; i++)
            await _ubt.ClaimAsync(TaskRef.Parse($"DM-{i}"), false, Agent(S1),
                Ct);
        var peek = await _sessions.PeekAsync(At(S1, Repo), Ct);
        var start = await _sessions.StartAsync(At(S1, Repo), Agent(S1), Ct);
        Assert.True(peek.Truncated);
        Assert.InRange(peek.Text.Length, 1, CapsuleLimits.Cap);
        Assert.InRange(start.Text.Length, 1, CapsuleLimits.Cap - CapsuleLimits.StaleReserve);
        Assert.Contains("older changes not shown", peek.Text, StringComparison.Ordinal);
        var rows = Rows(peek.Text, "changed");
        Assert.InRange(rows.Count, 1, 20);
        string[] newest =
        [
            "DM-10", "DM-9", "DM-8", "DM-7", "DM-6", "DM-5", "DM-4", "DM-3", "DM-2", "DM-1", "F-30", "DM-30", "F-29",
            "DM-29",
            "F-28", "DM-28", "F-27", "DM-27", "F-26", "DM-26"
        ];
        Assert.Equal(newest.Take(rows.Count),
            Ids(peek.Text), StringComparer.Ordinal);
        await _sessions.AckCapsuleAsync(Repo, start.LastSeq, Agent(S1), Ct);
        Assert.Empty(Rows(await PeekAsync(), "changed"));
    }

    [Fact]
    public async Task WithoutMemory_TaskChangesOnly()
    {
        await StartAsync();
        await FactAsync("Not shown without the memory service.", _cs);
        await _ubt.CreateTaskAsync(new NewTask("DM", "t1"), ChangeContext.Owner, Ct);
        var tasksOnly = new SessionService(_db.Writer, _db.Reader, _ubt, _db.Time);
        Assert.Equal(["DM-1"],
            Rows((await tasksOnly.PeekAsync(At(S1, Repo), Ct)).Text, "changed").Select(r => r.Split(',')[0]),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task Ack_CannotPassTheNewestChange_FactsIncluded()
    {
        await StartAsync();
        await _ubt.CreateTaskAsync(new NewTask("DM", "t1"), ChangeContext.Owner, Ct);
        var taskSeq = await _db.ScalarAsync("SELECT max(Seq) FROM log_Change WHERE Entity <> 'fact'");
        await FactAsync("Newer than every task change.", _cs);
        var factSeq = await _db.ScalarAsync("SELECT max(Seq) FROM log_Change WHERE Entity = 'fact'");
        await FactAsync("OT only.", _other);
        await _sessions.AckCapsuleAsync(Repo, long.MaxValue, Agent(S1), Ct);
        Assert.True(factSeq > taskSeq);
        Assert.Equal(factSeq, await MarkAsync());
        Assert.Equal(factSeq, await _memory.NewestFactSeqAsync(_cs, taskSeq, Ct));
        Assert.Empty(Rows(await PeekAsync(), "changed"));
        var later = await FactAsync("Made after the ack.", _cs);
        Assert.Equal([later.DisplayId], Ids(await PeekAsync()));
    }

    [Fact]
    public async Task NewFact_ThenVerified_StillShown()
    {
        await StartAsync();
        var fact = await FactAsync("Checked hourly.", _cs);
        await _memory.MarkVerifiedAsync(fact.Id, _db.Time.GetUtcNow(), ChangeContext.Hub,
            Ct);
        Assert.Equal([$"{fact.DisplayId},new fact,owner"], Rows(await DeliverAsync(), "changed"));
    }

    [Fact]
    public async Task StaleThenVerified_BetweenCapsules_NothingShown()
    {
        await StartAsync();
        var fact = await FactAsync("A fact.", _cs);
        await DeliverAsync();
        await _memory.MarkStaleAsync([fact.Id], "a.cs changed", ChangeContext.Hub, Ct);
        await _memory.MarkVerifiedAsync(fact.Id, _db.Time.GetUtcNow(), ChangeContext.Owner, Ct);
        Assert.Empty(Rows(await DeliverAsync(), "changed"));
    }

    [Fact]
    public async Task KindChange_Edited_HostileReason_StaysToon_Cut()
    {
        await StartAsync();
        var fact = await FactAsync("A fact.", _cs);
        await DeliverAsync();
        await _memory.UpdateFactAsync(new FactRef(fact.Id), new FactPatch(Kind: "rule"), fact.Revision,
            ChangeContext.Owner, Ct);
        Assert.Equal([$"{fact.DisplayId},fact edited,owner"], Rows(await DeliverAsync(), "changed"));
        var reason = "check \"x, y\" failed: " + new string('e', 200);
        await _memory.MarkStaleAsync([fact.Id], reason, ChangeContext.Hub, Ct);
        var row = Assert.Single(Rows(await DeliverAsync(), "changed"));
        var expected = "fact stale: " + reason[..79] + "…";
        Assert.Equal($"{fact.DisplayId},\"{expected.Replace("\"", "\\\"", StringComparison.Ordinal)}\",hub", row);
    }

    [Fact]
    public async Task ScanUsedUp_SaysOlderChanges()
    {
        await StartAsync();
        var older = await FactAsync("Made before the burst.", _cs);
        var busy = await FactAsync("Re-marked again and again.", _cs);
        for (var i = 0; i < 501; i++)
        {
            await _memory.MarkStaleAsync([busy.Id], $"reason {i}", ChangeContext.Hub, Ct);
            await _memory.MarkVerifiedAsync(busy.Id, _db.Time.GetUtcNow(), ChangeContext.Hub, Ct);
        }

        await _memory.MarkStaleAsync([busy.Id], "for good", ChangeContext.Hub,
            Ct);
        var text = await PeekAsync();
        Assert.Equal([busy.DisplayId], Ids(text)); // the older fact's row lies past the rows one capsule reads
        Assert.Contains("older changes not shown", text, StringComparison.Ordinal);
        Assert.NotEqual(older.Id, busy.Id);
    }

    [Fact]
    public async Task TwentyOneFactChanges_OlderSaid_MarkAtTheNewest()
    {
        await StartAsync();
        for (var i = 0; i < 21; i++)
            await FactAsync($"Fact {i}.", _cs);
        var capsule = await _sessions.StartAsync(At(S1, Repo), Agent(S1), Ct);
        Assert.Equal(20, Rows(capsule.Text, "changed").Count);
        Assert.Contains("older changes not shown", capsule.Text, StringComparison.Ordinal);
        Assert.Equal(await _db.ScalarAsync("SELECT max(Seq) FROM log_Change WHERE Entity = 'fact'"), capsule.LastSeq);
    }

    [Fact]
    public async Task Supersede_IntoAnotherOrganisation_ShownAsRetiredHere_NewThere()
    {
        await StartAsync(new Dictionary<string, string>(StringComparer.Ordinal) { ["Contoso"] = "Acme" });
        var fact = await FactAsync("The VPN drops at night.",
            null);
        await DeliverAsync();
        var next = await _memory.UpdateFactAsync(new FactRef(fact.Id), new FactPatch("The Contoso VPN drops at night."),
            fact.Revision,
            ChangeContext.Owner, Ct);
        Assert.Equal(_work, next.OrgId);
        Assert.Equal([$"{fact.DisplayId},fact retired,owner"], Rows(await DeliverAsync(), "changed"));
        var acme = await _sessions.PeekAsync(At(S2, AcmeRepo), Ct);
        Assert.Equal([$"{next.DisplayId},new fact,owner"], Rows(acme.Text, "changed"));
    }

    [Fact]
    public async Task ManualRetire_ReasonSuperseded_StillRetired()
    {
        await StartAsync();
        var fact = await FactAsync("A fact.", _cs);
        await DeliverAsync();
        await _memory.RetireFactAsync(new FactRef(fact.Id), "superseded", ChangeContext.Owner, Ct);
        Assert.Equal([$"{fact.DisplayId},fact retired,owner"], Rows(await DeliverAsync(), "changed"));
    }

    [Fact]
    public async Task WorkProject_SeesItsOrganisationWideFacts()
    {
        await StartAsync();
        var work = await FactAsync("Acme tickets need a link.", null, _work);
        await FactAsync("Personal only.", null);
        Assert.Equal([work.DisplayId], Ids((await _sessions.PeekAsync(At(S2, AcmeRepo), Ct)).Text));
    }
}