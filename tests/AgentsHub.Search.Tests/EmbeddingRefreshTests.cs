using System.Globalization;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Search.Embeddings;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.Search.Tests;

public sealed class EmbeddingRefreshTests : IAsyncDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private TempHubDb _db = null!;
    private MemoryService _memory = null!;
    private long _org;
    private FactEmbeddingStore _store = null!;

    public async ValueTask DisposeAsync()
    {
        if (_db is not null)
            await _db.DisposeAsync();
    }

    private static IReadOnlyList<ReadOnlyMemory<float>> Plain(IReadOnlyList<string> texts, FakeEmbeddingModel m)
    {
        return [.. texts.Select(m.Vector)];
    }

    private async Task StartAsync()
    {
        _db = await TempHubDb.CreateAsync(SearchTestHost.UbtAndMemory, null, SearchTestHost.Derived);
        var ubt = new UbtService(_db.Writer, _db.Reader, _db.Time);
        _memory = new MemoryService(_db.Writer, _db.Reader, ubt, WorkTermMatcher.None);
        _store = new FactEmbeddingStore(_db.Writer, _db.Reader);
        _org = await ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, None);
    }

    private Task<FactView> AddAsync(string text, string? why = null)
    {
        return _memory.AddFactAsync(new NewFact(_org, null, FactType.Feedback, text, why), ChangeContext.Owner, None);
    }

    [Fact]
    public async Task NewFact_Embedded()
    {
        await StartAsync();
        var model = new FakeEmbeddingModel();
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        var f = await AddAsync("Kettle descaled monthly.", "scale builds up.");
        Assert.Equal(1, await refresh.PendingAsync(None));
        Assert.Equal(1, await refresh.RunOnceAsync(10, None));
        Assert.Equal(["Kettle descaled monthly.\nscale builds up."], model.Embedded);
        Assert.Equal(0, await refresh.PendingAsync(None));
        Assert.Equal(0, await refresh.RunOnceAsync(10, None));
        var stored = Assert.Single(await _store.AllAsync(model.Info.Name, None));
        Assert.Equal((f.Id, _org), (stored.FactId, stored.OrgId));
        Assert.Equal(model.Vector("Kettle descaled monthly.\nscale builds up.").ToArray(), stored.Vector.ToArray());
    }

    [Fact]
    public async Task ChangedText_ReEmbedded()
    {
        await StartAsync();
        var model = new FakeEmbeddingModel();
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        var f = await AddAsync("Old text.");
        await refresh.RunOnceAsync(10, None);
        var same = await _memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(Kind: "rule"), f.Revision,
            ChangeContext.Owner, None);
        Assert.Equal(0, await refresh.PendingAsync(None));
        await _memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch("New text."), same.Revision, ChangeContext.Owner,
            None);
        Assert.Equal(1, await refresh.RunOnceAsync(10, None));
        Assert.Equal("New text.", model.Embedded[^1]);
    }

    [Fact]
    public async Task SameFact_NewHash_ReEmbedsInPlace()
    {
        await StartAsync();
        var model = new FakeEmbeddingModel();
        var f = await AddAsync("Text.");
        await new EmbeddingRefresh(_store, model, new Eco()).RunOnceAsync(10, None);
        // the stored hash no longer matches what the fact would be embedded by (as after a changed embedding text rule)
        await _store.SaveAsync(model.Info.Name, [(new PendingEmbedding(f.Id, "x", "stale-hash"), model.Vector("x"))],
            ChangeContext.Hub, None);
        Assert.Equal(1, await new EmbeddingRefresh(_store, model, new Eco()).PendingAsync(None));
    }

    [Fact]
    public async Task ModelChange_ReEmbedsAll()
    {
        await StartAsync();
        await AddAsync("One.");
        await AddAsync("Two.");
        await new EmbeddingRefresh(_store, new FakeEmbeddingModel("model-a"), new Eco()).RunOnceAsync(10, None);
        var b = new EmbeddingRefresh(_store, new FakeEmbeddingModel("model-b"), new Eco());
        Assert.Equal(2, await b.PendingAsync(None));
        Assert.Equal(2, await b.RunOnceAsync(10, None));
        Assert.Equal(2, (await _store.AllAsync("model-a", None)).Count);
    }

    [Fact]
    public async Task RecipeChange_ReEmbedsAll_FactsGoInAsPassages()
    {
        await StartAsync();
        await AddAsync("One.");
        await AddAsync("Two.");
        var e5 = new EmbeddingRecipe(QueryPrefix: "query: ", PassagePrefix: "passage: ");
        var first = new FakeEmbeddingModel(e5.KeyFor("e5"));
        Assert.Equal(2, await new EmbeddingRefresh(_store, first, new Eco()).RunOnceAsync(10, None));
        Assert.Equal([EmbedRole.Passage], first.Roles);

        Assert.Equal(0,
            await new EmbeddingRefresh(_store, new FakeEmbeddingModel(e5.KeyFor("e5")), new Eco()).PendingAsync(None));
        foreach (var changed in new[]
                 {
                     e5 with { PassagePrefix = "" }, e5 with { QueryPrefix = "" },
                     e5 with { Pooling = EmbeddingRecipe.ClsPooling }
                 })
            Assert.Equal(2,
                await new EmbeddingRefresh(_store, new FakeEmbeddingModel(changed.KeyFor("e5")), new Eco())
                    .PendingAsync(None));
    }

    [Fact]
    public async Task Paused_EmbedsNothing()
    {
        await StartAsync();
        var model = new FakeEmbeddingModel();
        var eco = new Eco { Paused = true };
        var refresh = new EmbeddingRefresh(_store, model, eco);
        await AddAsync("One.");
        Assert.Equal(0, await refresh.RunOnceAsync(10, None));
        Assert.Equal(0, model.Calls);
        eco.Paused = false;
        Assert.Equal(1, await refresh.RunOnceAsync(10, None));
    }

    [Fact]
    public async Task RetiredFact_NotEmbedded()
    {
        await StartAsync();
        var model = new FakeEmbeddingModel();
        var f = await AddAsync("Soon gone.");
        await _memory.RetireFactAsync(new FactRef(f.Id), null, ChangeContext.Owner, None);
        Assert.Equal(0, await new EmbeddingRefresh(_store, model, new Eco()).RunOnceAsync(10, None));
    }

    [Fact]
    public async Task Batches_AndTheJob()
    {
        await StartAsync();
        for (var i = 0; i < 40; i++)
            await AddAsync($"Fact number {i}.");
        var model = new FakeEmbeddingModel();
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        Assert.Equal(10, await refresh.RunOnceAsync(10, None));
        var outcome = await new EmbedJob(refresh, _db.Time).RunAsync(null, None);
        Assert.Equal((true, "30 facts embedded"), (outcome.Ok, outcome.Detail));
        Assert.Equal(0, await refresh.PendingAsync(None));
    }

    [Fact]
    public async Task EmbeddingRows_AreNotInTheChangeLog()
    {
        await StartAsync();
        await AddAsync("One.");
        var rows = (await _db.LogAsync()).Count;
        await new EmbeddingRefresh(_store, new FakeEmbeddingModel(), new Eco()).RunOnceAsync(10, None);
        Assert.Equal(rows, (await _db.LogAsync()).Count);
        Assert.Equal(1, await _db.ScalarAsync("SELECT count(*) FROM mem_FactEmbedding"));
    }

    [Fact]
    public async Task OneBadFact_Skipped_OthersEmbedded()
    {
        await StartAsync();
        var model = new ScriptedModel((texts, m) =>
            texts.Any(t => t.Contains("Poison", StringComparison.Ordinal))
                ? throw new InvalidOperationException("poisoned")
                : Plain(texts, m));
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        await AddAsync("Alpha.");
        var poison = await AddAsync("Poison here.");
        await AddAsync("Beta.");
        var outcome = await new EmbedJob(refresh, _db.Time).RunAsync(null, None);
        Assert.Equal((true, $"2 facts embedded, 1 skipped (F-{poison.Id}: the model failed: poisoned)"),
            (outcome.Ok, outcome.Detail));
        Assert.Equal(1 + 3 + 1 + 1,
            model.Calls); // the batch, one call per fact, the probe that clears the model, the bad fact once more
        Assert.Equal(0, await refresh.PendingAsync(None));
        Assert.Equal(2,
            (await _store.AllAsync(model.Info.Name, None)).Count);
        Assert.Equal(EmbedBatch.Empty, await refresh.RunBatchAsync(10, None));
        await _memory.UpdateFactAsync(new FactRef(poison.Id), new FactPatch("Cured text."), poison.Revision,
            ChangeContext.Owner, None);
        Assert.Equal(1, await refresh.RunOnceAsync(10, None));
    }

    [Theory]
    [InlineData("nan", "not finite")]
    [InlineData("infinity", "not finite")]
    [InlineData("long", "not normalised")]
    [InlineData("zero", "not normalised")]
    [InlineData("short", "31 values, the model has 32")]
    public async Task BadVector_Skipped(string kind, string reason)
    {
        await StartAsync();
        var model = new ScriptedModel((texts, m) =>
        [
            .. texts.Select(t => t.StartsWith("Bad", StringComparison.Ordinal) ? Bad(m.Vector(t), kind) : m.Vector(t))
        ]);
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        await AddAsync("Good one.");
        var bad = await AddAsync("Bad one.");
        var batch = await refresh.RunBatchAsync(10, None);
        Assert.Equal(1, batch.Embedded);
        var skipped = Assert.Single(batch.Skipped);
        Assert.Equal(bad.Id, skipped.FactId);
        Assert.Contains(reason, skipped.Reason, StringComparison.Ordinal);
        Assert.Equal(1 + 1 + 1,
            model.Calls);
        Assert.Equal(0, await refresh.PendingAsync(None));
    }

    private static ReadOnlyMemory<float> Bad(ReadOnlyMemory<float> good, string kind)
    {
        var v = good.ToArray();
        switch (kind)
        {
            case "nan":
                v[3] = float.NaN;
                return v;
            case "infinity":
                v[0] = float.PositiveInfinity;
                return v;
            case "long":
                return v.Select(x => x * 1.5f).ToArray();
            case "zero":
                return new float[v.Length];
            default:
                return v.AsMemory(0, v.Length - 1);
        }
    }

    [Fact]
    public async Task WrongCount_RetriedOneByOne()
    {
        await StartAsync();
        var model = new ScriptedModel((texts, m) =>
            texts.Count > 1 ? [.. texts.Skip(1).Select(m.Vector)] : Plain(texts, m));
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        for (var i = 0; i < 3; i++)
            await AddAsync($"Fact {i}.");
        Assert.Equal(3, await refresh.RunOnceAsync(10, None));
        Assert.Equal(1 + 3, model.Calls);
        Assert.Equal(3, (await _store.AllAsync(model.Info.Name, None)).Count);
    }

    /// <summary>When nothing of a batch can be embedded the model is down, not the facts bad: nothing is skipped and the run fails, so the next run tries them all again.</summary>
    [Fact]
    public async Task ModelDown_NothingSkipped_RunFails()
    {
        await StartAsync();
        var model = new ScriptedModel((_, _) => throw new IOException("the worker's pipe is gone"));
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        await AddAsync("One.");
        await AddAsync("Two.");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => refresh.RunBatchAsync(10, None));
        Assert.Contains("the worker's pipe is gone", ex.Message, StringComparison.Ordinal);
        Assert.Equal(2, await refresh.PendingAsync(None));
        model.Answer = Plain;
        Assert.Equal(2, await refresh.RunOnceAsync(10, None));
    }

    [Fact]
    public async Task PausedJob_SaysPaused()
    {
        await StartAsync();
        await AddAsync("One.");
        var outcome =
            await new EmbedJob(new EmbeddingRefresh(_store, new FakeEmbeddingModel(), new Eco { Paused = true }),
                _db.Time).RunAsync(null, None);
        Assert.Equal((true, "paused (emergency or unreadable flag), 1 pending"), (outcome.Ok, outcome.Detail));
    }

    [Fact]
    public async Task SavedBatch_InvalidatesTheIndex()
    {
        await StartAsync();
        var spy = new SpyIndex();
        var eco = new Eco { Paused = true };
        var refresh = new EmbeddingRefresh(_store, new FakeEmbeddingModel(), eco, spy);
        await AddAsync("One.");
        await refresh.RunOnceAsync(10, None);
        Assert.Equal(0, spy.Invalidations);
        eco.Paused = false;
        await refresh.RunOnceAsync(10, None);
        Assert.Equal(1, spy.Invalidations);
        await refresh.RunOnceAsync(10, None);
        Assert.Equal(1, spy.Invalidations);
    }

    [Fact]
    public async Task RealStore_RealIndex_RetiredFactsLeave()
    {
        await StartAsync();
        var model = new FakeEmbeddingModel();
        var dir = Directory.CreateTempSubdirectory("aghub-vectors-").FullName;
        try
        {
            using var index = new Int8VectorIndex(_store, model.Info.Name, dir, new FakeTimeProvider());
            var refresh = new EmbeddingRefresh(_store, model, new Eco(), index);
            var kettle = await AddAsync("Kettle descaled monthly.");
            var bread = await AddAsync("Bread rises overnight.");
            var query = model.Vector("Kettle descaled monthly.");
            Assert.Empty(await index.SearchAsync(query, 5, None));
            Assert.Equal(2, await refresh.RunOnceAsync(10, None));
            var hits = await index.SearchAsync(query, 5, None);
            Assert.Equal([kettle.Id, bread.Id], hits.Select(h => h.FactId));
            Assert.Equal(1f, hits[0].Score, 1e-5f);
            _db.Time.Advance(TimeSpan.FromSeconds(1));
            await _memory.RetireFactAsync(new FactRef(kettle.Id), null, ChangeContext.Owner, None);
            Assert.Equal([bread.Id], (await _store.AllAsync(model.Info.Name, None)).Select(v => v.FactId));
            Assert.Equal([bread.Id],
                (await index.SearchAsync(query, 5, None)).Select(h => h.FactId));
            _db.Time.Advance(TimeSpan.FromSeconds(1));
            await _memory.UpdateFactAsync(new FactRef(bread.Id), new FactPatch("Bread rises in four hours."),
                bread.Revision, ChangeContext.Owner, None);
            Assert.Empty(await index.SearchAsync(query, 5, None));
            Assert.Equal(1, await refresh.RunOnceAsync(10, None));
            Assert.Single(await index.SearchAsync(query, 5, None));
        }
        finally
        {
            TempDirs.DeleteTree(dir);
        }
    }

    [Fact]
    public async Task VersionAndNewest_OnARealFile()
    {
        await StartAsync();
        var model = new FakeEmbeddingModel();
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        Assert.Equal(EmbeddingVersion.None, await _store.VersionAsync(model.Info.Name, None));
        Assert.Null(await _store.NewestAsync(model.Info.Name, None));
        var one = await AddAsync("One.");
        var two = await AddAsync("Two.");
        _db.Time.Advance(TimeSpan.FromMinutes(1));
        var embeddedAt = _db.Time.GetUtcNow();
        await refresh.RunOnceAsync(10, None);
        Assert.Equal(new EmbeddingVersion(embeddedAt, 0, 2), await _store.VersionAsync(model.Info.Name, None));
        Assert.Equal(embeddedAt, await _store.NewestAsync(model.Info.Name, None));
        _db.Time.Advance(TimeSpan.FromMinutes(1));
        await _memory.RetireFactAsync(new FactRef(one.Id), null, ChangeContext.Owner, None);
        Assert.Equal(new EmbeddingVersion(embeddedAt, 1, 2),
            await _store.VersionAsync(model.Info.Name, None));
        // the importer closes an archived card's facts at the file's time, which may lie ahead of now: a later retirement must still show
        await using (var conn = HubDb.Open(_db.Options, false))
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE mem_Fact SET ValidTo = $at WHERE Id = $id";
            cmd.Parameters.AddWithValue("$at",
                DateTimeOffset.Parse("2030-01-01T00:00:00Z", CultureInfo.InvariantCulture).ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$id", one.Id);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync(None));
        }

        await _memory.RetireFactAsync(new FactRef(two.Id), null, ChangeContext.Owner, None);
        Assert.Equal(new EmbeddingVersion(embeddedAt, 2, 2), await _store.VersionAsync(model.Info.Name, None));
        Assert.Equal(EmbeddingVersion.None, await _store.VersionAsync("another-model", None));
    }

    [Fact]
    public async Task SkippedAndDamagedRows_LeftOut()
    {
        await StartAsync();
        var model = new FakeEmbeddingModel();
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        var one = await AddAsync("One.");
        var two = await AddAsync("Two.");
        await refresh.RunOnceAsync(10, None);
        await _store.SkipAsync(model.Info.Name, [new PendingEmbedding(two.Id, "Two.", FactEmbeddingStore.Hash("Two."))],
            ChangeContext.Hub, None);
        Assert.Equal([one.Id], (await _store.AllAsync(model.Info.Name, None)).Select(v => v.FactId));
        Assert.Equal(2,
            (await _store.VersionAsync(model.Info.Name, None)).Rows);
        Assert.Equal(0, await refresh.PendingAsync(None));
        await using (var conn = HubDb.Open(_db.Options, false))
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE mem_FactEmbedding SET Vector = x'000102030405' WHERE FactId = $id";
            cmd.Parameters.AddWithValue("$id", one.Id);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync(None));
        }

        Assert.Empty(await _store.AllAsync(model.Info.Name, None));
        Assert.Equal([one.Id], (await _store.PendingAsync(model.Info.Name, 10, None)).Select(p => p.FactId));
        Assert.Equal(1, await refresh.RunOnceAsync(10, None));
        Assert.Equal([one.Id], (await _store.AllAsync(model.Info.Name, None)).Select(v => v.FactId));
    }

    [Fact]
    public void FromBytes_RefusesAPartialValue()
    {
        Assert.Throws<InvalidDataException>(() => FactEmbeddingStore.FromBytes([0, 0, 128, 63, 1, 2]));
        Assert.Equal(new[] { 1f }, FactEmbeddingStore.FromBytes([0, 0, 128, 63]).ToArray());
    }

    [Fact]
    public async Task ModelIndex_Migrated_AndUsed()
    {
        await StartAsync();
        Assert.Equal(1,
            await _db.ScalarAsync(
                "SELECT count(*) FROM sqlite_master WHERE type = 'index' AND name = 'IX_mem_FactEmbedding_Model_EmbeddedAt'"));
        Assert.Equal(1,
            await _db.ScalarAsync(
                "SELECT count(*) FROM __ef_mem WHERE MigrationId = '20261007063719_EmbeddingVersionIndexes'"));
        await using var conn = HubDb.Open(_db.Options, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "EXPLAIN QUERY PLAN SELECT max(EmbeddedAt) FROM mem_FactEmbedding WHERE Model = 'm'";
        var plan = new List<string>();
        await using (var r = await cmd.ExecuteReaderAsync(None))
        {
            while (await r.ReadAsync(None))
                plan.Add(r.GetString(3));
        }

        Assert.Contains(plan, line => line.Contains("IX_mem_FactEmbedding_Model_EmbeddedAt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnlyBadFactsPending_SkippedWhenTheProbeWorks()
    {
        await StartAsync();
        var model = new ScriptedModel((texts, m) =>
            texts.Any(t => t.Contains("Poison", StringComparison.Ordinal))
                ? throw new InvalidOperationException("poisoned")
                : Plain(texts, m));
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        var poison = await AddAsync("Poison alone.");
        var batch = await refresh.RunBatchAsync(10, None);
        Assert.Equal((0, poison.Id), (batch.Embedded, Assert.Single(batch.Skipped).FactId));
        Assert.Equal(0, await refresh.PendingAsync(None));
    }

    [Fact]
    public async Task ModelGoesDownMidway_NothingSkipped()
    {
        await StartAsync();
        var calls = 0;
        var model = new ScriptedModel((texts, m) =>
            ++calls == 2 ? Plain(texts, m) : throw new IOException("the worker restarts"));
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        await AddAsync("One.");
        await AddAsync("Two.");
        await AddAsync("Three.");
        var batch = await refresh.RunBatchAsync(10, None);
        Assert.Equal(1, batch.Embedded);
        Assert.Empty(batch.Skipped);
        Assert.Equal(2, await refresh.PendingAsync(None));
        model.Answer = Plain;
        Assert.Equal(2, await refresh.RunOnceAsync(10, None));
    }

    [Fact]
    public async Task BadVectorOnlyInABatch_RetriedAlone_Saved()
    {
        await StartAsync();
        var model = new ScriptedModel((texts, m) =>
        [
            .. texts.Select(t =>
                texts.Count > 1 && t.StartsWith("Glitch", StringComparison.Ordinal)
                    ? Bad(m.Vector(t), "nan")
                    : m.Vector(t))
        ]);
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        await AddAsync("Good one.");
        await AddAsync("Glitch one.");
        var batch = await refresh.RunBatchAsync(10, None);
        Assert.Equal(2, batch.Embedded);
        Assert.Empty(batch.Skipped);
    }

    [Fact]
    public async Task ModelTimeout_IsAFailure_NotACancellation()
    {
        await StartAsync();
        var model = new ScriptedModel((texts, m) =>
            texts.Any(t => t.StartsWith("Slow", StringComparison.Ordinal))
                ? throw new TaskCanceledException("timed out")
                : Plain(texts, m));
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        await AddAsync("Fast one.");
        var slow = await AddAsync("Slow one.");
        var batch = await refresh.RunBatchAsync(10, None);
        Assert.Equal((1, slow.Id), (batch.Embedded, Assert.Single(batch.Skipped).FactId));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await AddAsync("Another.");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh.RunBatchAsync(10, cts.Token));
    }

    [Fact]
    public async Task ModelUnavailable_StopsTheRun_SkipsNothing()
    {
        await StartAsync();
        var model = new TopicModel("kettle") { Down = true };
        var refresh = new EmbeddingRefresh(_store, model, new Eco());
        await AddAsync("Kettle descaled monthly.");
        await AddAsync("Kettle is red.");
        await Assert.ThrowsAsync<EmbeddingUnavailableException>(() => refresh.RunBatchAsync(10, None));
        Assert.Equal(2, await refresh.PendingAsync(None));
        model.Down = false;
        Assert.Equal(2, (await refresh.RunBatchAsync(10, None)).Embedded);
    }

    private sealed class Eco : IEcoSignal
    {
        public bool Paused { get; set; }
    }

    private sealed class ScriptedModel(
        Func<IReadOnlyList<string>, FakeEmbeddingModel, IReadOnlyList<ReadOnlyMemory<float>>> answer) : IEmbeddingModel
    {
        public FakeEmbeddingModel Inner { get; } = new();

        public Func<IReadOnlyList<string>, FakeEmbeddingModel, IReadOnlyList<ReadOnlyMemory<float>>> Answer
        {
            get;
            set;
        } = answer;

        public int Calls { get; private set; }
        public EmbeddingModelInfo Info => Inner.Info;

        public Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
            CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(Answer(texts, Inner));
        }
    }

    private sealed class SpyIndex : IVectorIndex
    {
        public int Invalidations { get; private set; }

        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k,
            IReadOnlyCollection<long>? orgIds, CancellationToken ct)
        {
            throw new NotSupportedException();
        }

        public Task<int> CountAsync(CancellationToken ct)
        {
            throw new NotSupportedException();
        }

        public void Invalidate()
        {
            Invalidations++;
        }
    }
}