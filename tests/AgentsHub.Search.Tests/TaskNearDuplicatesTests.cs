using System.Numerics.Tensors;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Search.Embeddings;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Search.Tests;

public sealed class TaskNearDuplicatesTests
{
    private static readonly CancellationToken None = SearchTestHost.None;

    [Fact]
    public async Task Find_Rewording_LiveTasksOfTheProject_AtMostThree_BestFirst()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var tasks = new Tasks(h);
        var ids = new List<string>();
        for (var i = 0; i < 4; i++)
            ids.Add((await h.TaskAsync("HOME", "descale the kettle monthly")).DisplayId);
        await h.TaskAsync("GARDEN", "descale the kettle monthly");
        var model = new FakeEmbeddingModel();
        await tasks.EmbedAsync(model);

        var check = await tasks.Check(model)
            .FindAsync("HOME", "monthly descale the kettle", null, None); // the fake ignores word order

        Assert.Null(check.NotRun);
        Assert.Equal(ids.Take(TaskNearDuplicates.Shown), check.Duplicates.Select(d => d.DisplayId));
        Assert.All(check.Duplicates, d => Assert.Equal("descale the kettle monthly", d.Title));
    }

    [Fact]
    public async Task Find_DoneDroppedOrAnotherProjectsTask_NotCandidate_EvenFromAStaleIndex()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var tasks = new Tasks(h);
        var done = await h.TaskAsync("HOME", "descale the kettle monthly");
        var dropped = await h.TaskAsync("HOME", "descale the kettle monthly");
        var garden = await h.TaskAsync("GARDEN", "descale the kettle monthly");
        var live = new List<TaskView>();
        foreach (var status in new[]
                 {
                     ItemStatus.Open, ItemStatus.InProgress, ItemStatus.Waiting, ItemStatus.Deferred, ItemStatus.Watch
                 })
            live.Add(await h.Ubt.CreateTaskAsync(new NewTask("HOME", "descale the kettle monthly", Status: status),
                ChangeContext.Owner, None));
        await h.Ubt.SetStatusAsync(new TaskRef(done.DisplayId), ItemStatus.Done, null, null, ChangeContext.Owner, None);
        await h.Ubt.SetStatusAsync(new TaskRef(dropped.DisplayId), ItemStatus.Dropped, null, null, ChangeContext.Owner,
            None);
        var index = new FixedIndex(new VectorHit(done.Id, 1), new VectorHit(dropped.Id, 1),
            new VectorHit(garden.Id, 1));

        var stale = await tasks.Check(new FakeEmbeddingModel(), index)
            .FindAsync("HOME", "monthly descale the kettle", null, None);
        var found = new List<string>();
        foreach (var t in live)
            found.AddRange((await tasks.Check(new FakeEmbeddingModel(), new FixedIndex(new VectorHit(t.Id, 1)))
                    .FindAsync("HOME", "monthly descale the kettle", null, None))
                .Duplicates.Select(d => d.DisplayId));

        Assert.Empty(stale.Duplicates);
        Assert.Null(stale.NotRun);
        Assert.Equal(live.Select(t => t.DisplayId),
            found);
    }

    [Fact]
    public async Task Find_AtTheThreshold_Duplicate_JustBelow_None()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var tasks = new Tasks(h);
        var kept = await h.TaskAsync("HOME", "kettle");

        var at = await tasks.Check(new FakeEmbeddingModel(), new FixedIndex(new VectorHit(kept.Id, 0.85f)), 0.85f)
            .FindAsync("HOME", "kettle", null, None);
        var below = await tasks.Check(new FakeEmbeddingModel(), new FixedIndex(new VectorHit(kept.Id, 0.85f)), 0.8501f)
            .FindAsync("HOME", "kettle", null, None);

        Assert.Equal([kept.DisplayId], at.Duplicates.Select(d => d.DisplayId));
        Assert.Empty(below.Duplicates);
    }

    [Fact]
    public async Task Find_NearCopyWithAnotherId_Vetoed()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var tasks = new Tasks(h);
        await h.TaskAsync("HOME", "the nightly deploy reads ticket F-101 first");
        var model = new FakeEmbeddingModel();
        await tasks.EmbedAsync(model);
        const string text = "the nightly deploy reads ticket F-202 first";
        var cosine = TensorPrimitives.Dot(model.Vector("the nightly deploy reads ticket F-101 first").Span,
            model.Vector(text).Span);

        var check = await tasks.Check(model, threshold: cosine - 1e-4).FindAsync("HOME", text, null, None);

        Assert.InRange(cosine, 0.5f, 0.99f);
        Assert.Equal(TaskNearCheck.None, check);
    }

    [Fact]
    public async Task Find_DescriptionIsPartOfTheText()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var tasks = new Tasks(h);
        var kept = await h.Ubt.CreateTaskAsync(new NewTask("HOME", "kettle", Description: "descale it monthly"),
            ChangeContext.Owner, None);
        var model = new FakeEmbeddingModel();
        await tasks.EmbedAsync(model);

        var check = await tasks.Check(model).FindAsync("HOME", "kettle", "monthly descale it", None);

        Assert.Equal(["kettle\ndescale it monthly"], model.Embedded.Take(1));
        Assert.Equal([kept.DisplayId], check.Duplicates.Select(d => d.DisplayId));
    }

    [Fact]
    public async Task Find_NoVectorsYet_NotRun_NewTasksSinceTheEmbedRun_Named()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var tasks = new Tasks(h);
        await h.TaskAsync("HOME", "descale the kettle monthly");
        var model = new FakeEmbeddingModel();

        var before = await tasks.Check(model).FindAsync("HOME", "monthly descale the kettle", null, None);
        await tasks.EmbedAsync(model);
        await h.TaskAsync("HOME", "water the plants");
        var after = await tasks.Check(model).FindAsync("HOME", "feed the cat", null, None);

        Assert.Equal(new TaskNearCheck([], "no task vectors yet (the embed job has not run)"),
            before with { Duplicates = [] });
        Assert.Empty(before.Duplicates);
        Assert.Null(after.NotRun);
        Assert.Equal("1 live task(s) of HOME added or changed since the last embed run were not compared",
            after.Unchecked);
    }

    [Fact]
    public async Task Find_AnyOtherFailure_NotRun_CallerCancelPropagates()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var tasks = new Tasks(h);
        await h.TaskAsync("HOME", "kettle");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var check = await tasks.Check(new FakeEmbeddingModel(),
                new ThrowingIndex(new InvalidOperationException("database is locked")))
            .FindAsync("HOME", "kettle", null, None);

        Assert.Equal("the check failed: InvalidOperationException: database is locked", check.NotRun);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            tasks.Check(new FakeEmbeddingModel(), new ThrowingIndex(new InvalidOperationException("x")))
                .FindAsync("HOME", "kettle", null, cancelled.Token));
    }

    [Fact]
    public async Task FactFind_AnyOtherFailure_NotRun()
    {
        await using var h = await SearchTestHost.CreateAsync();
        await h.FactAsync(h.Personal, null, "kettle descaled monthly");

        var check = await new NearDuplicates(h.Memory, new FakeEmbeddingModel(),
                new ThrowingIndex(new InvalidOperationException("database is locked")))
            .FindAsync(h.Personal, new NewFact(h.Personal, null, FactType.Feedback, "monthly kettle descaled"), None);

        Assert.Equal(new NearCheck(null, "the check failed: InvalidOperationException: database is locked"), check);
    }

    [Fact]
    public async Task Find_NoModel_NotRun()
    {
        await using var h = await SearchTestHost.CreateAsync();

        var check = await new Tasks(h).Check(null).FindAsync("HOME", "x", null, None);

        Assert.StartsWith("no embedding model is configured", check.NotRun, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_ModelDown_NotRun()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var tasks = new Tasks(h);
        await h.TaskAsync("HOME", "kettle descaled monthly");
        var fake = new FakeEmbeddingModel();
        await tasks.EmbedAsync(fake);

        var check = await tasks.Check(new TopicModel("kettle") { Down = true },
                new ExactIndex(tasks.Vectors, fake.Info.Name))
            .FindAsync("HOME", "monthly kettle descaled", null, None);

        Assert.Equal("the worker is down", check.NotRun);
        Assert.Empty(check.Duplicates);
    }

    [Fact]
    public async Task Find_SlowerThanTheCap_NotRun()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var tasks = new Tasks(h);
        await h.TaskAsync("HOME", "kettle descaled monthly");
        var fake = new FakeEmbeddingModel();
        await tasks.EmbedAsync(fake);

        var check = await tasks.Check(new SilentModel(), new ExactIndex(tasks.Vectors, fake.Info.Name),
                cap: TimeSpan.FromMilliseconds(100))
            .FindAsync("HOME", "monthly kettle descaled", null, None);

        Assert.Empty(check.Duplicates);
        Assert.Equal("it took longer than 0.1 s", check.NotRun);
    }

    [Fact]
    public async Task Refresh_TasksMadeBeforeTheVectors_Embedded_ClosedOnesNot()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var tasks = new Tasks(h);
        await h.TaskAsync("HOME", "one");
        await h.TaskAsync("GARDEN", "two");
        var closed = await h.TaskAsync("HOME", "three");
        await h.Ubt.SetStatusAsync(new TaskRef(closed.DisplayId), ItemStatus.Done, null, null, ChangeContext.Owner,
            None);
        var refresh = new EmbeddingRefresh(tasks.Vectors, new FakeEmbeddingModel(), new NoEco());
        Assert.Equal(2, await refresh.PendingAsync(None));

        var outcome = await new EmbedJob(new EmbeddingRefresh(h.Store, new FakeEmbeddingModel(), new NoEco()),
                h.Db.Time, tasks: refresh)
            .RunAsync(null, None);

        Assert.Equal("0 facts embedded, 2 tasks embedded", outcome.Detail);
        Assert.Equal(0, await refresh.PendingAsync(None));
        Assert.Equal(2, (await tasks.Vectors.AllAsync("fake-model-1", None)).Count);
    }

    private sealed class Tasks(SearchTestHost h)
    {
        public TaskEmbeddingStore Store { get; } = new(h.Db.Writer, h.Db.Reader);

        public TaskVectorStore Vectors => new(Store);

        public async Task EmbedAsync(IEmbeddingModel model)
        {
            var refresh = new EmbeddingRefresh(Vectors, model, new NoEco());
            while (await refresh.RunOnceAsync(32, None) > 0)
            {
            }
        }

        public TaskNearDuplicates Check(IEmbeddingModel? model, IVectorIndex? index = null,
            double threshold = TaskNearDuplicates.DefaultThreshold,
            TimeSpan? cap = null)
        {
            return new TaskNearDuplicates(Store, model,
                index ?? (model is null ? null : new ExactIndex(Vectors, model.Info.Name)),
                threshold, cap);
        }
    }

    private sealed class NoEco : IEcoSignal
    {
        public bool Paused => false;
    }

    private sealed class FixedIndex(params VectorHit[] hits) : IVectorIndex
    {
        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct)
        {
            return SearchAsync(query, k, null, ct);
        }

        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k,
            IReadOnlyCollection<long>? orgIds, CancellationToken ct)
        {
            return Task.FromResult<IReadOnlyList<VectorHit>>(hits);
        }

        public Task<int> CountAsync(CancellationToken ct)
        {
            return Task.FromResult(hits.Length);
        }

        public void Invalidate()
        {
        }
    }

    private sealed class ThrowingIndex(Exception failure) : IVectorIndex
    {
        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct)
        {
            return SearchAsync(query, k, null, ct);
        }

        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k,
            IReadOnlyCollection<long>? orgIds, CancellationToken ct)
        {
            throw failure;
        }

        public Task<int> CountAsync(CancellationToken ct)
        {
            return Task.FromResult(1);
        }

        public void Invalidate()
        {
        }
    }

    private sealed class SilentModel : IEmbeddingModel
    {
        public EmbeddingModelInfo Info { get; } = new("silent-1", 32, 512);

        public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
            CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return [];
        }
    }
}