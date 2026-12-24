using System.Text.Json;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public class FactHistoryTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task AsOf_BeforeCreate_Null_AfterUpdate_OldText()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var before = h.Time.GetUtcNow();
        h.Time.Advance(TimeSpan.FromMinutes(1));
        var f = await h.Memory.AddFactAsync(h.Fact("Old."), ChangeContext.Owner, None);
        h.Time.Advance(TimeSpan.FromMinutes(1));
        var created = h.Time.GetUtcNow();
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(Kind: "late-kind"), f.Revision,
            ChangeContext.Owner, None);

        Assert.Null(await h.Memory.FactAsOfAsync(new FactRef(f.Id), before, None));
        var then = await h.Memory.FactAsOfAsync(new FactRef(f.Id), created, None);
        Assert.Equal(("Old.", (string?)null, 1L), (then!.Text, then.Kind, then.Revision));
        Assert.Equal("late-kind", (await h.Memory.FactAsOfAsync(new FactRef(f.Id), h.Time.GetUtcNow(), None))!.Kind);
    }

    [Fact]
    public async Task Supersede_OldFactAsOf_StillHasItsText()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var f = await h.Memory.AddFactAsync(h.Fact("Old."), ChangeContext.Owner, None);
        var at = h.Time.GetUtcNow();
        h.Time.Advance(TimeSpan.FromMinutes(1));
        var next = await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch("New."), f.Revision,
            ChangeContext.Owner, None);
        Assert.Equal("Old.", (await h.Memory.FactAsOfAsync(new FactRef(f.Id), at, None))!.Text);
        Assert.Null(await h.Memory.FactAsOfAsync(new FactRef(next.Id), at, None));
    }

    [Fact]
    public async Task EveryMutation_OneLogRow()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var start = (await h.Db.LogAsync()).Count;

        async Task<IReadOnlyList<ChangeRow>> Since(int from)
        {
            return [.. (await h.Db.LogAsync()).Skip(from)];
        }

        var f = await h.Memory.AddFactAsync(h.Fact("Text.", card: "kettle"), ChangeContext.Owner, None);
        var add = await Since(start);
        Assert.Equal([("fact", "create"), ("card-fact", "create")], add.Select(r => (r.Entity, r.Op)));

        var mark = (await h.Db.LogAsync()).Count;
        await h.Memory.MarkStaleAsync([f.Id], "x changed", ChangeContext.Hub, None);
        Assert.Equal([("fact", "update")], (await Since(mark)).Select(r => (r.Entity, r.Op)));

        mark = (await h.Db.LogAsync()).Count;
        var now = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch("New."), now.Revision, ChangeContext.Owner,
            None);
        var update = await Since(mark);
        Assert.Equal([("fact", "create"), ("fact", "update"), ("card-fact", "update")],
            update.Select(r => (r.Entity, r.Op)));
        Assert.Single(update.Select(r => r.At).Distinct());
        Assert.Contains("\"validTo\"", update[1].Changed, StringComparison.Ordinal);

        mark = (await h.Db.LogAsync()).Count;
        await h.Memory.RetireFactAsync(new FactRef(f.Id + 1), null, ChangeContext.Owner, None);
        Assert.Equal([("fact", "update"), ("card-fact", "update")], (await Since(mark)).Select(r => (r.Entity, r.Op)));
        Assert.All(await Since(start), r => Assert.NotEqual("delete", r.Op));
        Assert.All(await Since(start),
            r => Assert.True(JsonElement.Parse(r.After).TryGetProperty("orgId", out _)));
        Assert.All((await h.Db.LogAsync()).Skip(start).Where(r => r.Entity == "card-fact"),
            r => Assert.Contains($"\"cardId\":{card}", r.After, StringComparison.Ordinal));
    }

    private static async Task<long> SeqAsync(MemoryTestHost h)
    {
        return (await h.Db.LogAsync()).Select(r => r.Seq).DefaultIfEmpty(0).Max();
    }

    private static Task<(long Id, long Revision)> ConflictAsync(MemoryTestHost h, long cardId, long? hubFact,
        long? fileFact, string notice = FileConflict.FileEditApplied)
    {
        return h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var row = db.Conflicts.Add(new FileConflict
            {
                OrgId = h.Personal, CardId = cardId, HubFactId = hubFact, FileFactId = fileFact, HubText = "hub",
                FileText = "file", Notice = notice,
                DetectedAt = s.Now
            }).Entity;
            await db.SaveChangesAsync(ct);
            return (row.Id, row.Revision);
        }, None);
    }

    private static Task<FileConflict> ConflictRowAsync(MemoryTestHost h, long id)
    {
        return h.Db.Reader.ReadAsync<MemoryDbContext, FileConflict>(
            (db, ct) => db.Conflicts.AsNoTracking().SingleAsync(x => x.Id == id, ct), None);
    }

    private static async Task<(long Card, FactView Hub, FactView File, (long Id, long Revision) Conflict)>
        BothSidesAsync(MemoryTestHost h,
            DirectoryState state = DirectoryState.Flipped, string hubText = "Hub words.", string? hubWhy = null)
    {
        var (_, card) = await h.SeedCardAsync("kettle", state);
        var hub = await h.Memory.AddFactAsync(h.Fact(hubText, why: hubWhy), ChangeContext.Owner, None);
        await h.ShowInCardAsync(card, hub.Id);
        var file = await h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var old = db.Facts.Single(f => f.Id == hub.Id);
            var next = db.Facts.Add(new Fact
            {
                OrgId = old.OrgId, Type = old.Type, Text = "File words.", NormalizedHash = "f", ValidFrom = s.Now,
                SourceKind = "card", SupersedesId = old.Id,
                CreatedAt = s.Now, UpdatedAt = s.Now
            }).Entity;
            (old.ValidTo, old.RetireReason, old.UpdatedAt) = (s.Now, FileConflict.FileEditApplied, s.Now);
            await db.SaveChangesAsync(ct);
            db.CardFacts.Single(x => x.FactId == old.Id && !x.IsRemoved).FactId = next.Id;
            await db.SaveChangesAsync(ct);
            return next.Id;
        }, None);
        var conflict = await ConflictAsync(h, card, hub.Id, file);
        return (card, hub, await h.Memory.GetFactAsync(new FactRef(file), None), conflict);
    }

    [Fact]
    public async Task History_Paged_NewestFirst_WithStaleAndVerify()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var f = await h.Memory.AddFactAsync(h.Fact("Text."), ChangeContext.Owner, None);
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.Memory.MarkStaleAsync([f.Id], "x changed", ChangeContext.Hub, None);
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.Memory.MarkVerifiedAsync(f.Id, h.Time.GetUtcNow(), ChangeContext.Owner, None);
        var now = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(Kind: "rule"), now.Revision,
            ChangeContext.Owner, None);

        var page = await h.Memory.FactHistoryAsync(new FactRef(f.Id), 2, null, None);
        Assert.Equal((4, true), (page.Total, page.HasMore));
        Assert.Equal(["update", "update"], page.Items.Select(i => i.Op));
        Assert.Equal([new FactFieldDiff("kind", null, "rule")], page.Items[0].Changes);
        Assert.Contains(new FactFieldDiff("isStale", "true", "false"), page.Items[1].Changes);
        Assert.Contains(page.Items[1].Changes, d => d.Field == "verifiedAt" && d.From is null && d.To!.EndsWith('Z'));
        Assert.Contains(new FactFieldDiff("staleReason", "x changed", null), page.Items[1].Changes);
        Assert.DoesNotContain(page.Items.SelectMany(i => i.Changes), d => d.Field is "revision" or "updatedAt");

        var rest = await h.Memory.FactHistoryAsync(new FactRef(f.Id), 2, page.Items[^1].Seq, None);
        Assert.Equal((4, false), (rest.Total, rest.HasMore));
        Assert.Equal(["update", "create"], rest.Items.Select(i => i.Op));
        Assert.Contains(new FactFieldDiff("isStale", "false", "true"), rest.Items[0].Changes);
        Assert.Empty(rest.Items[1].Changes);
        Assert.All(page.Items.Concat(rest.Items), i => Assert.Equal(f.Id, i.FactId));
        Assert.Equal(page.Items.Concat(rest.Items).Select(i => i.Seq).OrderDescending(),
            page.Items.Concat(rest.Items).Select(i => i.Seq));
        Assert.Contains("1..20",
            (await Assert.ThrowsAsync<RefusedException>(() =>
                h.Memory.FactHistoryAsync(new FactRef(f.Id), 21, null, None))).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task History_ProvenanceFromLog()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var site = new ChangeContext("site:0123456789abcdef", null, null, "owner", null);
        var f = await h.Memory.AddFactAsync(h.Fact("Text."), site, None);

        var item = Assert.Single((await h.Memory.FactHistoryAsync(new FactRef(f.Id), 20, null, None)).Items);
        Assert.Equal(new FactProvenance(h.Time.GetUtcNow(), "owner", "site:0123456789abcdef"), item.By);
    }

    [Fact]
    public async Task Chain_OlderAndNewer_CappedAt20()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var chain = new List<FactView> { await h.Memory.AddFactAsync(h.Fact("Words 0."), ChangeContext.Owner, None) };
        for (var i = 1; i <= 23; i++)
            chain.Add(await h.Memory.UpdateFactAsync(new FactRef(chain[^1].Id), new FactPatch($"Words {i}."),
                chain[^1].Revision, ChangeContext.Owner, None));
        var ids = chain.Select(f => f.Id).ToList();

        var last = await h.Memory.FactChainAsync(new FactRef(ids[23]), 20, None);
        Assert.Equal(ids[3..23], last.Older.Select(f => f.Id));
        Assert.Empty(last.Newer);
        Assert.True(last.Capped);
        var first = await h.Memory.FactChainAsync(new FactRef(ids[0]), 20, None);
        Assert.Equal(ids[1..21], first.Newer.Select(f => f.Id));
        Assert.Empty(first.Older);
        Assert.True(first.Capped);
        var middle = await h.Memory.FactChainAsync(new FactRef(ids[10]), 20, None);
        Assert.Equal(ids[..10], middle.Older.Select(f => f.Id));
        Assert.Equal(ids[11..24], middle.Newer.Select(f => f.Id));
        Assert.False(middle.Capped);
        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.FactChainAsync(new FactRef(ids[0]), 21, None));
    }

    [Fact]
    public async Task Chain_MergedInto_IsLastNewer()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var a = await h.Memory.AddFactAsync(h.Fact("Alpha."), ChangeContext.Owner, None);
        var a2 = await h.Memory.UpdateFactAsync(new FactRef(a.Id), new FactPatch("Alpha two."), a.Revision,
            ChangeContext.Owner, None);
        var keep = await h.Memory.AddFactAsync(h.Fact("Alpha kept."), ChangeContext.Owner, None);
        await h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(a2.Id), ChangeContext.Owner, None);

        Assert.Equal([a2.Id, keep.Id],
            (await h.Memory.FactChainAsync(new FactRef(a.Id), 20, None)).Newer.Select(f => f.Id));
        var mid = await h.Memory.FactChainAsync(new FactRef(a2.Id), 20, None);
        Assert.Equal([a.Id], mid.Older.Select(f => f.Id));
        Assert.Equal([keep.Id], mid.Newer.Select(f => f.Id));
        Assert.False(mid.Capped);
    }

    [Fact]
    public async Task ChangedIds_CardFactAndConflictRows_MapToFacts()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var x = (await h.Memory.AddFactAsync(h.Fact("X."), ChangeContext.Owner, None)).Id;
        var y = (await h.Memory.AddFactAsync(h.Fact("Y."), ChangeContext.Owner, None)).Id;
        var z = (await h.Memory.AddFactAsync(h.Fact("Z."), ChangeContext.Owner, None)).Id;
        var f = await h.Memory.AddFactAsync(h.Fact("F.", card: "kettle"), ChangeContext.Owner, None);
        var start = await SeqAsync(h);

        await h.ShowInCardAsync(card, z);
        await ConflictAsync(h, card, x, y);
        var mid = await SeqAsync(h);
        var g = await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch("G."), f.Revision, ChangeContext.Owner,
            None);
        var end = await SeqAsync(h);

        var first = await h.Memory.ChangedFactIdsAsync(start, mid, 200, None);
        Assert.Equal([x, y, z], first.FactIds);
        Assert.Equal((mid, false), (first.UntilSeq, first.Truncated));
        var second = await h.Memory.ChangedFactIdsAsync(mid, end, 200, None);
        Assert.Equal([f.Id, g.Id], second.FactIds);
        Assert.Empty((await h.Memory.ChangedFactIdsAsync(end, end, 200, None)).FactIds);
        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.ChangedFactIdsAsync(end, start, 200, None));
    }

    [Fact]
    public async Task ChangedIds_OverCap_Truncated()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var start = await SeqAsync(h);
        var ids = new List<long>();
        for (var i = 0; i < 10; i++)
            ids.Add((await h.Memory.AddFactAsync(h.Fact($"Fact {i}."), ChangeContext.Owner, None)).Id);
        var end = await SeqAsync(h);

        var page = await h.Memory.ChangedFactIdsAsync(start, end, 3, None);
        Assert.Equal(ids[..3], page.FactIds);
        Assert.True(page.Truncated);
        Assert.True(page.UntilSeq < end);
        var all = new List<long>(page.FactIds);
        for (var from = page.UntilSeq; ;)
        {
            var next = await h.Memory.ChangedFactIdsAsync(from, end, 3, None);
            all.AddRange(next.FactIds);
            if (!next.Truncated)
                break;
            from = next.UntilSeq;
        }

        Assert.Equal(ids, all);
        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.ChangedFactIdsAsync(start, end, 201, None));
    }

    [Fact]
    public async Task Retire_StaleRevision_Conflict()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var f = await h.Memory.AddFactAsync(h.Fact("Text.", card: "kettle"), ChangeContext.Owner, None);
        await h.Memory.MarkStaleAsync([f.Id], "x changed", ChangeContext.Hub, None);
        var log = (await h.Db.LogAsync()).Count;

        var ex = await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            h.Memory.RetireFactAsync(new FactRef(f.Id), null, f.Revision, ChangeContext.Owner, None));
        Assert.Equal(("fact", f.Id, (long?)(f.Revision + 1)), (ex.Entity, ex.Id, ex.CurrentRevision));
        var still = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.Null(still.ValidTo);
        Assert.Equal(["/mem/Flipped/kettle.md"], still.Cards);
        Assert.Equal(log, (await h.Db.LogAsync()).Count);
        Assert.All(await h.CardFactsAsync(card), cf => Assert.False(cf.IsRemoved));

        await h.Memory.RetireFactAsync(new FactRef(f.Id), "gone", still.Revision, ChangeContext.Owner, None);
        Assert.Equal("gone", (await h.Memory.GetFactAsync(new FactRef(f.Id), None)).RetireReason);
    }

    [Fact]
    public async Task Retire_NamesCardsLeft()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var f = await h.Memory.AddFactAsync(h.Fact("Text.", card: "kettle"), ChangeContext.Owner, None);
        Assert.Equal(["/mem/Flipped/kettle.md"], (await h.Memory.GetFactAsync(new FactRef(f.Id), None)).Cards);

        await h.Memory.RetireFactAsync(new FactRef(f.Id), null, f.Revision, ChangeContext.Owner, None);

        var after = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.NotNull(after.ValidTo);
        Assert.Empty(after.Cards);
        Assert.All(await h.CardFactsAsync(card), cf => Assert.True(cf.IsRemoved));
        var log = (await h.Db.LogAsync()).Count;
        await h.Memory.RetireFactAsync(new FactRef(f.Id), null, after.Revision, ChangeContext.Owner, None);
        Assert.Equal(log, (await h.Db.LogAsync()).Count);
    }

    [Fact]
    public async Task Resolve_KeepFile_ClosesOnly()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (card, hub, file, conflict) = await BothSidesAsync(h);
        var log = (await h.Db.LogAsync()).Count;

        var kept = await h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.KeepFile, conflict.Revision,
            ChangeContext.Owner, None);

        Assert.Equal((file.Id, file.Revision, "File words."), (kept!.Id, kept.Revision, kept.Text));
        Assert.NotNull((await ConflictRowAsync(h, conflict.Id)).ResolvedAt);
        Assert.Equal([("conflict", "update")], (await h.Db.LogAsync()).Skip(log).Select(r => (r.Entity, r.Op)));
        Assert.NotNull((await h.Memory.GetFactAsync(new FactRef(hub.Id), None)).ValidTo);
        Assert.Equal([file.Id], (await h.CardFactsAsync(card)).Where(cf => !cf.IsRemoved).Select(cf => cf.FactId));
    }

    [Fact]
    public async Task Resolve_UseDatabase_SupersedesAndCloses_OneTransaction()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (card, _, file, conflict) = await BothSidesAsync(h);
        h.Memory.FaultAfterSupersede = () => throw new InvalidOperationException("fault inside the write");
        var log = (await h.Db.LogAsync()).Count;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.UseDatabase, conflict.Revision,
                ChangeContext.Owner, None));

        Assert.Equal(log, (await h.Db.LogAsync()).Count);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(file.Id), None)).ValidTo);
        Assert.Null((await ConflictRowAsync(h, conflict.Id)).ResolvedAt);
        Assert.Equal([file.Id], (await h.CardFactsAsync(card)).Where(cf => !cf.IsRemoved).Select(cf => cf.FactId));

        h.Memory.FaultAfterSupersede = null;
        var next = await h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.UseDatabase, conflict.Revision,
            ChangeContext.Owner, None);
        Assert.Equal(("Hub words.", (long?)file.Id), (next!.Text, next.SupersedesId));
        Assert.NotNull((await h.Memory.GetFactAsync(new FactRef(file.Id), None)).ValidTo);
        Assert.NotNull((await ConflictRowAsync(h, conflict.Id)).ResolvedAt);
        Assert.Equal([next.Id], (await h.CardFactsAsync(card)).Where(cf => !cf.IsRemoved).Select(cf => cf.FactId));
        var rows = (await h.Db.LogAsync()).Skip(log).ToList();
        Assert.Equal([("fact", "create"), ("fact", "update"), ("card-fact", "update"), ("conflict", "update")],
            rows.Select(r => (r.Entity, r.Op)));
        Assert.Single(rows.Select(r => r.WriteId).Distinct());
    }

    [Fact]
    public async Task Resolve_UseDatabase_MultiLineTextWithWhy_ExactFields()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, _, _, conflict) = await BothSidesAsync(h, hubText: "a\nb", hubWhy: "w");

        var next = await h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.UseDatabase, conflict.Revision,
            ChangeContext.Owner, None);

        Assert.Equal(("a\nb", "w", (string?)null), (next!.Text, next.Why, next.HowToApply));
    }

    [Fact]
    public async Task Resolve_HubRetired_RetireAgain_UseDatabaseRefused()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var f = await h.Memory.AddFactAsync(h.Fact("Kept by the file.", card: "kettle"), ChangeContext.Owner, None);
        var conflict = await ConflictAsync(h, card, null, f.Id);

        Assert.Contains("retire it again", (await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.UseDatabase, conflict.Revision,
                ChangeContext.Owner, None))).Message, StringComparison.Ordinal);
        Assert.Null(await h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.RetireAgain, conflict.Revision,
            ChangeContext.Owner, None));

        Assert.NotNull((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).ValidTo);
        Assert.All(await h.CardFactsAsync(card), cf => Assert.True(cf.IsRemoved));
        Assert.NotNull((await ConflictRowAsync(h, conflict.Id)).ResolvedAt);
    }

    [Fact]
    public async Task Resolve_FileDropped_OnlyKeepFile()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var hub = await h.Memory.AddFactAsync(h.Fact("Edited by the hub."), ChangeContext.Owner, None);
        await h.Memory.RetireFactAsync(new FactRef(hub.Id), "dropped by the file", ChangeContext.Hub, None);
        var conflict = await ConflictAsync(h, card, hub.Id, null);

        foreach (var choice in new[] { ConflictChoice.UseDatabase, ConflictChoice.RetireAgain })
            Assert.Equal("the file dropped this fact: add it again in the file",
                (await Assert.ThrowsAsync<RefusedException>(() =>
                    h.Memory.ResolveConflictAsync(conflict.Id, choice, conflict.Revision, ChangeContext.Owner, None)))
                .Message);
        Assert.Null((await ConflictRowAsync(h, conflict.Id)).ResolvedAt);
        Assert.Null(await h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.KeepFile, conflict.Revision,
            ChangeContext.Owner, None));
        Assert.NotNull((await ConflictRowAsync(h, conflict.Id)).ResolvedAt);
    }

    [Fact]
    public async Task Resolve_ContentKeptNotice_KeepFileCloses()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var conflict = await ConflictAsync(h, card, null, null,
            FileConflict.ContentKept + " /mem/Flipped/.aghub-kept/kettle.md");

        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.UseDatabase, conflict.Revision,
                ChangeContext.Owner, None));
        Assert.Null(await h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.KeepFile, conflict.Revision,
            ChangeContext.Owner, None));
        Assert.NotNull((await ConflictRowAsync(h, conflict.Id)).ResolvedAt);
    }

    [Fact]
    public async Task DismissSimilar_Recorded_Idempotent_PairOrderFree()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var a = (await h.Memory.AddFactAsync(h.Fact("A."), ChangeContext.Owner, None)).Id;
        var b = (await h.Memory.AddFactAsync(h.Fact("B."), ChangeContext.Owner, None)).Id;
        var c = (await h.Memory.AddFactAsync(h.Fact("C.", h.Work), ChangeContext.Owner, None)).Id;
        var log = (await h.Db.LogAsync()).Count;

        await h.Memory.DismissSimilarAsync(new FactRef(a), new FactRef(b), ChangeContext.Owner, None);
        await h.Memory.DismissSimilarAsync(new FactRef(b), new FactRef(a), ChangeContext.Owner, None);
        await h.Memory.DismissSimilarAsync(new FactRef(c), new FactRef(a), ChangeContext.Owner, None);

        var rows = await h.Db.Reader.ReadAsync<MemoryDbContext, List<SimilarDismissal>>(
            (db, ct) => db.SimilarDismissals.OrderBy(x => x.Id).ToListAsync(ct), None);
        Assert.Equal([(a, b, h.Personal), (a, c, h.Work)], rows.Select(x => (x.FactA, x.FactB, x.OrgId)));
        Assert.Equal([("similar-dismissal", "create"), ("similar-dismissal", "create")],
            (await h.Db.LogAsync()).Skip(log).Select(r => (r.Entity, r.Op)));
        Assert.Equal([(b, a), (c, a)], await h.Memory.DismissedPairsAsync([(b, a), (b, c), (c, a)], None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.DismissSimilarAsync(new FactRef(a), new FactRef(a), ChangeContext.Owner, None));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Memory.DismissSimilarAsync(new FactRef(a), new FactRef(999), ChangeContext.Owner, None));
    }

    [Fact]
    public async Task Resolve_UseDatabase_ShadowCard_Refused()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, _, file, conflict) = await BothSidesAsync(h, DirectoryState.Shadow);

        var ex = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.UseDatabase, conflict.Revision,
                ChangeContext.Owner, None));
        Assert.Equal("the file is still the truth of /mem/Shadow/kettle.md: switch its directory first", ex.Message);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(file.Id), None)).ValidTo);
        Assert.Null((await ConflictRowAsync(h, conflict.Id)).ResolvedAt);
    }

    [Fact]
    public async Task Resolve_Twice_Refused()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, _, _, conflict) = await BothSidesAsync(h);
        await h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.KeepFile, conflict.Revision,
            ChangeContext.Owner, None);
        var closed = await ConflictRowAsync(h, conflict.Id);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.KeepFile, conflict.Revision, ChangeContext.Owner,
                None));
        Assert.Equal($"conflict {conflict.Id} is already resolved", (await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.ResolveConflictAsync(conflict.Id, ConflictChoice.UseDatabase, closed.Revision, ChangeContext.Owner,
                None))).Message);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Memory.ResolveConflictAsync(999, ConflictChoice.KeepFile, 1, ChangeContext.Owner, None));
    }
}