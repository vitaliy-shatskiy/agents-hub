using System.Numerics.Tensors;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory;
using AgentsHub.Search.Embeddings;
using AgentsHub.Ubt;

namespace AgentsHub.Search.Tests;

public sealed partial class HybridSearchTests
{
    private static readonly CancellationToken None = SearchTestHost.None;

    private static HybridQuery Q(string text, string? project = null, int limit = 10,
        IReadOnlyList<HitKind>? kinds = null)
    {
        return new HybridQuery(text, project, project is null, limit, kinds);
    }

    private static ArgumentException DimsMismatch(string parameterName)
    {
        return new ArgumentException("dims", parameterName);
    }

    [Fact]
    public async Task NoVectors_FallsBack_SaysSo()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var task = await h.TaskAsync("HOME", "Fix the lamp switch");
        var fact = await h.FactAsync(h.Personal, h.Home, "The lamp needs a 40 W bulb.");
        var model = new TopicModel("lamp", "bulb");

        foreach (var (search, why) in new[]
                     { (h.Search(), "no embedding model is configured"), (h.Search(model), "none exist yet") })
        {
            var page = await search.FindAsync(Q("lamp"), None);
            Assert.False(page.VectorsUsed);
            Assert.Contains(why, page.NoVectorsReason, StringComparison.Ordinal);
            Assert.Equal(new[] { task.DisplayId, fact.DisplayId }.Order(StringComparer.Ordinal),
                page.Hits.Select(x => x.Id).Order(StringComparer.Ordinal));
        }

        // an index with no vector is known before the query is embedded: no worker is woken for nothing
        Assert.Empty(model.Roles);
        await h.EmbedAsync(model);
        var used = await h.Search(model).FindAsync(Q("lamp"), None);
        Assert.Equal((true, null), (used.VectorsUsed, used.NoVectorsReason));
        model.Down = true;
        var down = await h.Search(model).FindAsync(Q("lamp"), None);
        Assert.False(down.VectorsUsed);
        Assert.Equal("the worker is down",
            down.NoVectorsReason);
        Assert.Equal(2, down.Hits.Count);
        Assert.DoesNotContain(down.Hits, x => x.Sources.Contains(HitSources.Vector, StringComparer.Ordinal));
    }

    [Fact]
    public async Task VectorDeadline_QueryVectorNotThereByThen_FullTextInTime()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var fact = await h.FactAsync(h.Personal, h.Home, "The lamp needs a 40 W bulb.");
        var topics = new TopicModel("lamp", "bulb");
        await h.EmbedAsync(topics);
        var stalled = new StalledQueries(topics);
        var query = Q("lamp", "HOME", kinds: [HitKind.Fact]) with
        {
            VectorDeadline = h.Db.Time.GetUtcNow() + TimeSpan.FromMilliseconds(300)
        };

        var find = h.Search(stalled).FindAsync(query, None);
        await stalled.Asked.Task.WaitAsync(TestTimeouts.Hang, None);
        h.Db.Time.Advance(TimeSpan.FromMilliseconds(300));
        // the wait is a guard against a hang only: the deadline is the fake clock's
        var page = await find.WaitAsync(TestTimeouts.Hang, None);

        Assert.False(page.VectorsUsed);
        Assert.Contains("deadline", page.NoVectorsReason, StringComparison.Ordinal);
        Assert.Equal(fact.DisplayId, Assert.Single(page.Hits).Id);
    }

    [Fact]
    public async Task TaskAndFact_BothFound()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var task = await h.TaskAsync("HOME", "Replace the lamp");
        var fts = await h.FactAsync(h.Personal, h.Home, "The lamp is on the landing.");
        // shares no word with the query, close in meaning (the model's 'light' axis): found by vectors only
        var near = await h.FactAsync(h.Personal, h.Home, "Light fittings take bayonet caps.");
        await h.FactAsync(h.Personal, h.Home, "The cat eats at six.");
        var model = new TopicModel("lamp|light", "cat");
        await h.EmbedAsync(model);
        var page = await h.Search(model).FindAsync(Q("lamp", "HOME"), None);

        Assert.True(page.VectorsUsed);
        var byId = page.Hits.ToDictionary(x => x.Id, StringComparer.Ordinal);
        Assert.Equal(HitKind.Task, byId[task.DisplayId].Kind);
        Assert.Equal("Replace the lamp", byId[task.DisplayId].Title);
        Assert.Contains(HitSources.Fts, byId[task.DisplayId].Sources, StringComparer.Ordinal);
        Assert.Equal(HitKind.Fact, byId[fts.DisplayId].Kind);
        Assert.Equal("The lamp is on the landing.", byId[fts.DisplayId].Title);
        Assert.Equal([HitSources.Fts, HitSources.Vector, HitSources.Recency], byId[fts.DisplayId].Sources);
        Assert.Equal([HitSources.Vector, HitSources.Recency], byId[near.DisplayId].Sources);
        Assert.Null(byId[near.DisplayId].Snippet);
        Assert.Equal(3, page.Hits.Count);
        Assert.Equal(fts.DisplayId, page.Hits[0].Id);
        Assert.True(page.Hits.Zip(page.Hits.Skip(1)).All(p => p.First.Score >= p.Second.Score));
        Assert.All((await h.Search(model).FindAsync(Q("lamp", "HOME", kinds: [HitKind.Fact]), None)).Hits,
            x => Assert.Equal(HitKind.Fact, x.Kind));
        var tasksOnly = await h.Search(model).FindAsync(Q("lamp", "HOME", kinds: [HitKind.Task]), None);
        Assert.Equal([task.DisplayId], tasksOnly.Hits.Select(x => x.Id), StringComparer.Ordinal);
        Assert.False(tasksOnly.VectorsUsed);
        // the facts went in as passages, every find's text as a query (the worker puts each role's prefix before it)
        Assert.Equal(EmbedRole.Passage, model.Roles[0]);
        Assert.All(model.Roles.Skip(1), r => Assert.Equal(EmbedRole.Query, r));
        Assert.Contains(EmbedRole.Query, model.Roles);
    }

    [Fact]
    public async Task GraphNeighbour_Found()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var fact = await h.FactAsync(h.Personal, h.Home, "The boiler pressure drops in winter.");
        var linked = await h.TaskAsync("HOME", "Call the plumber");
        var other = await h.TaskAsync("GARDEN", "Order seeds");
        NodeRef F = new(NodeKinds.Fact, fact.DisplayId),
            T = new(NodeKinds.Task, linked.DisplayId),
            O = new(NodeKinds.Task, other.DisplayId);
        await h.Graph.UpsertNodesAsync(h.Personal,
            [new NodeDraft(F, F.Key), new NodeDraft(T, T.Key), new NodeDraft(O, O.Key)], ChangeContext.Hub, None);
        await h.Graph.LinkAsync(F, EdgeKinds.Relates, T, ChangeContext.Hub, None);
        await h.Graph.LinkAsync(F, EdgeKinds.Relates, O, ChangeContext.Hub, None);

        var scoped = await h.Search().FindAsync(Q("boiler", "HOME"), None);
        Assert.Equal([fact.DisplayId, linked.DisplayId], scoped.Hits.Select(x => x.Id), StringComparer.Ordinal);
        Assert.Equal([HitSources.Graph, HitSources.Recency], scoped.Hits[1].Sources);
        Assert.Equal("Call the plumber", scoped.Hits[1].Title);
        var all = await h.Search().FindAsync(Q("boiler"), None);
        Assert.Contains(all.Hits, x => string.Equals(x.Id, other.DisplayId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task StaleFact_HitSaysStale()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var stale = await h.FactAsync(h.Personal, h.Home, "The fuse box is behind the door.");
        var fresh = await h.FactAsync(h.Personal, h.Home, "The fuse for the oven is 32 A.");
        var vectorOnly =
            await h.FactAsync(h.Personal, h.Home, "Breakers trip when the kettle and the oven run together.");
        await h.Memory.MarkStaleAsync([stale.Id, vectorOnly.Id], "the cited file changed", ChangeContext.Hub, None);
        var model = new TopicModel("fuse|breakers");
        await h.EmbedAsync(model);
        var page = await h.Search(model).FindAsync(Q("fuse", "HOME"), None);
        var byId = page.Hits.ToDictionary(x => x.Id, StringComparer.Ordinal);
        Assert.True(byId[stale.DisplayId].Stale);
        Assert.False(byId[fresh.DisplayId].Stale);
        var task = await h.TaskAsync("HOME", "Label the fuse box");
        Assert.False((await h.Search(model).FindAsync(Q("fuse", "HOME"), None)).Hits.Single(x => string.Equals(x.Id, task.DisplayId, StringComparison.Ordinal))
            .Stale);
        // a stale fact reached by the vectors alone ('breakers' shares the axis of 'fuse'; FTS does not match it) says so too
        Assert.Equal([HitSources.Vector, HitSources.Recency], byId[vectorOnly.DisplayId].Sources);
        Assert.True(byId[vectorOnly.DisplayId].Stale);
    }

    [Fact]
    public async Task Limit_RemainingCounted()
    {
        await using var h = await SearchTestHost.CreateAsync();
        for (var i = 0; i < 53; i++)
            await h.TaskAsync("HOME", $"Paint wall {i}");
        await h.FactAsync(h.Personal, h.Home, "Paint dries in four hours.");
        await h.FactAsync(h.Personal, h.Home, "Paint is in the shed.");
        var page = await h.Search().FindAsync(Q("paint", "HOME", 10), None);
        Assert.Equal(10, page.Hits.Count);
        Assert.Equal(55 - 10, page.Remaining); // 50 tasks and 2 facts fused, plus 3 tasks the tasks ranking left out
        var small = await h.Search().FindAsync(Q("paint", "HOME", 4, [HitKind.Fact]), None);
        Assert.Equal((2, 0), (small.Hits.Count, small.Remaining));
        await Assert.ThrowsAsync<RefusedException>(() => h.Search().FindAsync(Q("paint", limit: 0), None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Search().FindAsync(Q("paint", limit: 51), None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Search().FindAsync(Q(" "), None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Search().FindAsync(Q("paint", kinds: []), None));
    }

    [Fact]
    public async Task ProjectScope_Respected()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var homeTask = await h.TaskAsync("HOME", "Wire the porch lamp");
        var acmeTask = await h.TaskAsync("ACME", "Order lamp stock");
        var homeFact = await h.FactAsync(h.Personal, h.Home, "The porch lamp is on a timer.");
        var gardenFact = await h.FactAsync(h.Personal, h.Garden, "The garden lamp is solar.");
        var acmeFact = await h.FactAsync(h.Work, h.Acme, "Lamp stock is counted on Fridays.");
        var acmeNear = await h.FactAsync(h.Work, h.Acme, "Light stock arrives monthly.");
        var model = new TopicModel("lamp|light");
        await h.EmbedAsync(model);

        var home = await h.Search(model).FindAsync(Q("lamp", "home"), None);
        Assert.True(home.VectorsUsed);
        Assert.Equal(new[] { homeFact.DisplayId, homeTask.DisplayId }.Order(StringComparer.Ordinal),
            home.Hits.Select(x => x.Id).Order(StringComparer.Ordinal));
        var acme = await h.Search(model).FindAsync(Q("lamp", "ACME"), None);
        Assert.Equal(new[] { acmeFact.DisplayId, acmeNear.DisplayId, acmeTask.DisplayId }.Order(StringComparer.Ordinal),
            acme.Hits.Select(x => x.Id).Order(StringComparer.Ordinal));
        var all = await h.Search(model).FindAsync(Q("lamp"), None);
        Assert.True(all.VectorsUsed);
        Assert.Equal(
            new[] { homeFact.DisplayId, gardenFact.DisplayId, homeTask.DisplayId, acmeTask.DisplayId }.Order(
                StringComparer.Ordinal),
            all.Hits.Select(x => x.Id).Order(StringComparer.Ordinal));
        Assert.Equal(4, (await h.Search(model).FindAsync(new HybridQuery("lamp", "HOME", true), None)).Hits.Count);
        var named = await h.Search(model).FindAsync(new HybridQuery("lamp", null, true, OrgId: h.Work), None);
        Assert.Equal(
            new[] { acmeFact.DisplayId, acmeNear.DisplayId, homeTask.DisplayId, acmeTask.DisplayId }.Order(
                StringComparer.Ordinal),
            named.Hits.Select(x => x.Id).Order(StringComparer.Ordinal));
        var personal = await h.Search(model)
            .FindAsync(new HybridQuery("lamp", null, true, Kinds: [HitKind.Fact], OrgId: h.Personal), None);
        Assert.Equal(new[] { homeFact.DisplayId, gardenFact.DisplayId }.Order(StringComparer.Ordinal),
            personal.Hits.Select(x => x.Id).Order(StringComparer.Ordinal));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Search().FindAsync(new HybridQuery("lamp", "HOME", false, OrgId: h.Work), None));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Search().FindAsync(new HybridQuery("lamp", null, true, OrgId: 999), None));
        await Assert.ThrowsAsync<NotFoundException>(() => h.Search().FindAsync(Q("lamp", "NOPE"), None));
    }

    [Fact]
    public async Task GraphFacts_ScopedAndStale()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var seed = await h.FactAsync(h.Personal, h.Home, "The boiler is in the loft.");
        var mine = await h.FactAsync(h.Personal, h.Home, "Loft hatch sticks in damp weather.");
        var garden = await h.FactAsync(h.Personal, h.Garden, "Shed key hangs by the door.");
        var work = await h.FactAsync(h.Work, h.Acme, "Acme ladders are tagged yearly.");

        static NodeRef N(FactView f)
        {
            return new NodeRef(NodeKinds.Fact, f.DisplayId);
        }

        await h.Graph.UpsertNodesAsync(h.Personal, [
            new NodeDraft(N(seed), seed.DisplayId), new NodeDraft(N(mine), mine.DisplayId),
            new NodeDraft(N(garden), garden.DisplayId)
        ], ChangeContext.Hub, None);
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(N(work), work.DisplayId)], ChangeContext.Hub, None);
        foreach (var other in new[] { mine, garden, work })
            await h.Graph.LinkAsync(N(seed), EdgeKinds.Relates, N(other), ChangeContext.Hub, None);
        await h.Memory.MarkStaleAsync([mine.Id], "the loft was boarded", ChangeContext.Hub, None);

        var page = await h.Search().FindAsync(Q("boiler", "HOME"), None);
        Assert.Equal([seed.DisplayId, mine.DisplayId], page.Hits.Select(x => x.Id), StringComparer.Ordinal);
        Assert.True(page.Hits[1].Stale);
        Assert.Equal([HitSources.Graph, HitSources.Recency], page.Hits[1].Sources);
        var open = await h.Search().FindAsync(Q("boiler"), None);
        Assert.Equal(new[] { seed.DisplayId, mine.DisplayId, garden.DisplayId }.Order(StringComparer.Ordinal),
            open.Hits.Select(x => x.Id).Order(StringComparer.Ordinal));
        Assert.Equal(2, (await h.Search().FindAsync(Q("boiler", "HOME", kinds: [HitKind.Fact]), None)).Hits.Count);
    }

    [Fact]
    public async Task Recency_ByContentTime_ThirtyDays()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var old = await h.FactAsync(h.Personal, h.Home, "Gutter cleared in spring.");
        var oldTask = await h.TaskAsync("HOME", "Gutter bracket loose");
        h.Db.Time.Advance(TimeSpan.FromDays(31));
        var recent = await h.FactAsync(h.Personal, h.Home, "Gutter leaks at the corner.");
        // a stale mark moves UpdatedAt, not the wording's time: the old fact stays old
        await h.Memory.MarkStaleAsync([old.Id], "the gutter was replaced", ChangeContext.Hub, None);
        var page = await h.Search().FindAsync(Q("gutter", "HOME"), None);
        var byId = page.Hits.ToDictionary(x => x.Id, StringComparer.Ordinal);
        Assert.Equal([HitSources.Fts, HitSources.Recency], byId[recent.DisplayId].Sources);
        Assert.Equal([HitSources.Fts], byId[old.DisplayId].Sources);
        Assert.Equal([HitSources.Fts], byId[oldTask.DisplayId].Sources);
        var wide = new HybridSearchService(h.Ubt, h.Memory, h.Graph, new RankFusion(), h.Db.Time,
            options: new HybridSearchOptions(RecentDays: 40));
        Assert.All((await wide.FindAsync(Q("gutter", "HOME"), None)).Hits,
            x => Assert.Contains(HitSources.Recency, x.Sources, StringComparer.Ordinal));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HybridSearchService(h.Ubt, h.Memory, h.Graph,
            new RankFusion(), h.Db.Time,
            options: new HybridSearchOptions(RecentDays: -1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HybridSearchService(h.Ubt, h.Memory, h.Graph,
            new RankFusion(), h.Db.Time,
            options: new HybridSearchOptions(1.5)));
    }

    [Fact]
    public async Task Recency_NeverReordersTheVectorRanking()
    {
        await using var h = await SearchTestHost.CreateAsync();
        // found by vectors only ('attic' shares the axis of 'roof', no fact holds the word); the closest is the oldest, all within the window
        var closest = await h.FactAsync(h.Personal, h.Home, "Roof tiles.");
        h.Db.Time.Advance(TimeSpan.FromDays(1));
        var closer = await h.FactAsync(h.Personal, h.Home, "Roof meets wall.");
        h.Db.Time.Advance(TimeSpan.FromDays(1));
        var close = await h.FactAsync(h.Personal, h.Home, "Roof wall wall.");
        var model = new TopicModel("roof|attic", "wall");
        await h.EmbedAsync(model);
        var page = await h.Search(model).FindAsync(Q("attic", "HOME"), None);

        Assert.Equal([closest.DisplayId, closer.DisplayId, close.DisplayId], page.Hits.Select(x => x.Id), StringComparer.Ordinal);
        Assert.All(page.Hits, x => Assert.Equal([HitSources.Vector, HitSources.Recency], x.Sources));
        Assert.True(page.Hits[0].Score > page.Hits[1].Score && page.Hits[1].Score > page.Hits[2].Score);
    }

    [Fact]
    public async Task Recency_BetterMatchStaysAboveANewerOne()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var better = await h.FactAsync(h.Personal, h.Home, "Gutter gutter gutter.");
        h.Db.Time.Advance(TimeSpan.FromDays(31));
        var newer = await h.FactAsync(h.Personal, h.Home,
            "The gutter by the long north wall drips at the far corner after every heavy rain.");
        var page = await h.Search().FindAsync(Q("gutter", "HOME"), None);

        Assert.Equal([better.DisplayId, newer.DisplayId], page.Hits.Select(x => x.Id), StringComparer.Ordinal);
        Assert.Equal([HitSources.Fts], page.Hits[0].Sources);
        Assert.Equal([HitSources.Fts, HitSources.Recency], page.Hits[1].Sources);
    }

    [Fact]
    public async Task Recency_BreaksATie_NewestFirst_ThenTheOlderByKey()
    {
        await using var h = await SearchTestHost.CreateAsync();
        // each is the first of its own full-text ranking: equal scores. By key a fact sorts before a task
        var oldFact = await h.FactAsync(h.Personal, h.Home, "The gutter leaks.");
        var oldTask = await h.TaskAsync("HOME", "Gutter bracket loose");
        var page = await h.Search().FindAsync(Q("gutter", "HOME"), None);
        Assert.Equal(page.Hits[0].Score, page.Hits[1].Score);

        h.Db.Time.Advance(TimeSpan.FromDays(31));
        Assert.Equal([oldFact.DisplayId, oldTask.DisplayId],
            (await h.Search().FindAsync(Q("gutter", "HOME"), None)).Hits.Select(x => x.Id), StringComparer.Ordinal);
        await h.Ubt.UpdateTaskAsync(TaskRef.Parse(oldTask.DisplayId), new TaskPatch("Gutter bracket loose again"),
            oldTask.Revision, ChangeContext.Owner, None);
        var tied = await h.Search().FindAsync(Q("gutter", "HOME"), None);
        Assert.Equal([oldTask.DisplayId, oldFact.DisplayId], tied.Hits.Select(x => x.Id), StringComparer.Ordinal);
        Assert.Equal(tied.Hits[0].Score, tied.Hits[1].Score);
        Assert.Equal([HitSources.Fts, HitSources.Recency], tied.Hits[0].Sources);
    }

    [Fact]
    public async Task Recency_BreaksATie_BetweenTwoRecentHits_ByDateNotByKey()
    {
        await using var h = await SearchTestHost.CreateAsync();
        // each is the first of its own full-text ranking: equal scores. By key the fact sorts before the task, but the task is newer
        var olderFact = await h.FactAsync(h.Personal, h.Home, "The gutter leaks.");
        h.Db.Time.Advance(TimeSpan.FromDays(2));
        var newerTask = await h.TaskAsync("HOME", "Gutter bracket loose");
        var page = await h.Search().FindAsync(Q("gutter", "HOME"), None);

        Assert.Equal(page.Hits[0].Score, page.Hits[1].Score);
        Assert.All(page.Hits, x => Assert.Contains(HitSources.Recency, x.Sources, StringComparer.Ordinal));
        Assert.Equal([newerTask.DisplayId, olderFact.DisplayId], page.Hits.Select(x => x.Id), StringComparer.Ordinal);
    }

    [Fact]
    public async Task VectorFloor_Respected()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var close = await h.FactAsync(h.Personal, h.Home, "Light and dog."); // cosine 0.71 with 'lamp'
        var far = await h.FactAsync(h.Personal, h.Home, "Light dog dog dog dog."); // cosine 0.24
        var model = new TopicModel("lamp|light", "dog");
        await h.EmbedAsync(model);
        var ids = (await h.Search(model).FindAsync(Q("lamp", "HOME"), None)).Hits.Select(x => x.Id).ToList();
        Assert.Contains(close.DisplayId, ids, StringComparer.Ordinal);
        Assert.DoesNotContain(far.DisplayId, ids, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Cosine_TheVectorSidesScore_AbsentWhereItScoredNone()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var task = await h.TaskAsync("HOME", "Fix the lamp switch");
        var both = await h.FactAsync(h.Personal, h.Home, "The lamp and the dog."); // fts + vector
        var near = await h.FactAsync(h.Personal, h.Home, "Light dog dog."); // vector only
        var far = await h.FactAsync(h.Personal, h.Home,
            "The lamp dog dog dog dog dog dog dog."); // fts; scored under the vector floor
        var model = new TopicModel("lamp|light", "dog");
        await h.EmbedAsync(model);
        var unembedded = await h.FactAsync(h.Personal, h.Home, "The lamp is new."); // fts only: no vector yet

        var page = await h.Search(model).FindAsync(Q("lamp", "HOME"), None);

        var byId = page.Hits.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var q = (await model.EmbedAsync(["lamp"], EmbedRole.Query, None))[0];

        async Task<double> CosineOfAsync(string text)
        {
            var f = (await model.EmbedAsync([text], EmbedRole.Passage, None))[0];
            return TensorPrimitives.Dot(q.Span, f.Span);
        }

        Assert.Equal(await CosineOfAsync(both.Text), byId[both.DisplayId].Cosine!.Value, 6);
        Assert.Equal(await CosineOfAsync(near.Text), byId[near.DisplayId].Cosine!.Value, 6);
        Assert.Equal([HitSources.Fts, HitSources.Recency], byId[far.DisplayId].Sources);
        Assert.Equal(await CosineOfAsync(far.Text), byId[far.DisplayId].Cosine!.Value,
            6);
        Assert.True(byId[far.DisplayId].Cosine < new HybridSearchOptions().VectorFloor);
        Assert.Null(byId[unembedded.DisplayId].Cosine);
        Assert.Null(byId[task.DisplayId].Cosine);
        Assert.All((await h.Search().FindAsync(Q("lamp", "HOME"), None)).Hits, x => Assert.Null(x.Cosine));
    }

    [Fact]
    public async Task ScopedVectors_NotCrowdedOutByAnotherOrganisation()
    {
        await using var h = await SearchTestHost.CreateAsync();
        for (var i = 0; i < 55; i++)
            await h.FactAsync(h.Work, h.Acme, $"Lamp lamp number {i}."); // cosine 1: the global top 50 is all Acme
        var mine = await h.FactAsync(h.Personal, h.Home, "Light and dog."); // cosine 0.71
        var model = new TopicModel("lamp|light", "dog");
        await h.EmbedAsync(model);
        var page = await h.Search(model).FindAsync(Q("lamp", "HOME"), None);
        Assert.Equal([mine.DisplayId], page.Hits.Select(x => x.Id), StringComparer.Ordinal);
        Assert.Equal([HitSources.Vector, HitSources.Recency], page.Hits[0].Sources);
    }

    [Fact]
    public async Task IndexHits_RetiredUnknownOtherOrg_Dropped()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var live = await h.FactAsync(h.Personal, h.Home, "Radiator valves turn clockwise.");
        var retired = await h.FactAsync(h.Personal, h.Home, "Radiator valves are brass.");
        await h.Memory.RetireFactAsync(new FactRef(retired.Id), "replaced", ChangeContext.Owner, None);
        var work = await h.FactAsync(h.Work, h.Acme, "Radiators at Acme are bled in October.");
        var model = new TopicModel("radiator");
        var index = new StubIndex(() =>
        [
            new VectorHit(999, 0.99f), new VectorHit(retired.Id, 0.98f), new VectorHit(work.Id, 0.97f),
            new VectorHit(live.Id, 0.9f)
        ]);
        var page = await h.Search(model, index).FindAsync(Q("thermostat", "HOME"), None);
        Assert.True(page.VectorsUsed);
        Assert.Equal([live.DisplayId], page.Hits.Select(x => x.Id), StringComparer.Ordinal);
        foreach (var e in new Exception[]
                     { new IOException("locked"), new InvalidDataException("bad"), DimsMismatch("dims") })
        {
            var failing = new StubIndex(() => throw e);
            var fallback = await h.Search(model, failing).FindAsync(Q("radiator", "HOME"), None);
            Assert.False(fallback.VectorsUsed);
            Assert.Equal([live.DisplayId], fallback.Hits.Select(x => x.Id), StringComparer.Ordinal);
        }
    }

    [Fact]
    public async Task Nearest_BestFactOfTheScope_NoneWithoutTheModel()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var live = await h.FactAsync(h.Personal, h.Home, "Radiator valves turn clockwise.");
        var retired = await h.FactAsync(h.Personal, h.Home, "Radiator valves are brass.");
        await h.Memory.RetireFactAsync(new FactRef(retired.Id), "replaced", ChangeContext.Owner, None);
        var work = await h.FactAsync(h.Work, h.Acme, "Radiators at Acme are bled in October.");
        var model = new TopicModel("radiator");
        var index = new StubIndex(() =>
        [
            new VectorHit(999, 0.99f), new VectorHit(retired.Id, 0.98f), new VectorHit(work.Id, 0.97f),
            new VectorHit(live.Id, 0.9f)
        ]);
        var home = (await h.Ubt.ProjectsAsync(None)).Single(p => string.Equals(p.Key, "HOME", StringComparison.Ordinal));

        Assert.Equal((live.Id, (double)0.9f),
            (await h.Search(model, index).NearestAsync("thermostat", home, None))!.Value);
        Assert.Equal([EmbedRole.Query], model.Roles);
        Assert.Null(await h.Search().NearestAsync("thermostat", home, None));
        model.Down = true;
        Assert.Null(await h.Search(model, index).NearestAsync("thermostat", home, None));
    }

    [Fact]
    public async Task Remaining_CountsFactsPastTheFirstFifty()
    {
        await using var h = await SearchTestHost.CreateAsync();
        for (var i = 0; i < 53; i++)
            await h.FactAsync(h.Personal, h.Home, $"Tile row {i} is grouted.");
        var page = await h.Search().FindAsync(Q("tile", "HOME"), None);
        Assert.Equal((10, 43), (page.Hits.Count, page.Remaining));
        var mem = await h.Memory.SearchFactsPageAsync("tile", OrgScope.Project(h.Home), 50, None);
        Assert.Equal((50, 3), (mem.Hits.Count, mem.Remaining));
    }
}
