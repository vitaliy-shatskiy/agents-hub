using System.Numerics.Tensors;
using AgentsHub.Memory;
using AgentsHub.Search.Embeddings;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.Search.Tests;

public sealed class VectorIndexTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly string _dir = Directory.CreateTempSubdirectory("aghub-vectors-").FullName;

    private string VectorsDir => Path.Combine(_dir, "vectors");

    public void Dispose()
    {
        TempDirs.DeleteTree(_dir);
    }

    private string[] Files(string pattern = "*.ahv")
    {
        return Directory.Exists(VectorsDir) ? Directory.GetFiles(VectorsDir, pattern) : [];
    }

    private static float[] Random(Random rng, int dims)
    {
        var v = new float[dims];
        for (var i = 0; i < dims; i++)
            v[i] = (float)(rng.NextDouble() * 2 - 1);
        var norm = MathF.Sqrt(v.Sum(x => x * x));
        return [.. v.Select(x => x / norm)];
    }

    private static float[] Near(Random rng, float[] center, float noise)
    {
        var v = center.Select(x => x + (float)((rng.NextDouble() * 2 - 1) * noise)).ToArray();
        var norm = MathF.Sqrt(v.Sum(x => x * x));
        return [.. v.Select(x => x / norm)];
    }

    private static double DotD(float[] a, ReadOnlySpan<float> b)
    {
        var s = 0d;
        for (var i = 0; i < a.Length; i++)
            s += (double)a[i] * b[i];
        return s;
    }

    [Fact]
    public async Task TopK_MatchesFloat32BruteForce()
    {
        var rng = new Random(11);
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        for (var i = 0; i < 10_000; i++)
            store.Vectors.Add(new StoredVector(i + 1, 1, Random(rng, 64)));
        using var index = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        for (var q = 0; q < 20; q++)
        {
            var query = Random(rng, 64);
            var expected = store.Vectors.Select(v => (v.FactId, Score: Dot(query, v.Vector.Span)))
                .OrderByDescending(x => x.Score).Take(10).Select(x => x.FactId);
            var hits = await index.SearchAsync(query, 10, None);
            Assert.Equal(expected, hits.Select(h => h.FactId));
            foreach (var h in hits)
                Assert.Equal(DotD(query, store.Vectors[(int)h.FactId - 1].Vector.Span), h.Score, 1e-6);
        }
    }

    /// <summary>400 near-duplicates in 384 dimensions differ by less than the int8 error, so the first pass alone would misorder them; 50 is the most a search may ask.</summary>
    [Fact]
    public async Task TopK_NearDuplicateCluster_384Dims_K50()
    {
        var rng = new Random(384);
        var center = Random(rng, 384);
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        for (var i = 0; i < 400; i++)
            store.Vectors.Add(new StoredVector(store.Vectors.Count + 1, 1, Near(rng, center, 0.004f)));
        for (var i = 0; i < 3000; i++)
            store.Vectors.Add(new StoredVector(store.Vectors.Count + 1, 1, Random(rng, 384)));
        var shuffled = store.Vectors.OrderBy(_ => rng.Next()).ToList();
        store.Vectors.Clear();
        store.Vectors.AddRange(shuffled);
        using var index = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        var byId = store.Vectors.ToDictionary(v => v.FactId);
        for (var q = 0; q < 10; q++)
        {
            var query = Near(rng, center, 0.004f);
            var brute = store.Vectors.Select(v => (v.FactId, Score: DotD(query, v.Vector.Span)))
                .OrderByDescending(x => x.Score).Take(50).ToList();
            var hits = await index.SearchAsync(query, 50, None);
            Assert.Equal(50, hits.Select(h => h.FactId).Distinct().Count());
            for (var i = 0; i < 50; i++)
            {
                Assert.Equal(DotD(query, byId[hits[i].FactId].Vector.Span), hits[i].Score, 1e-6);
                Assert.Equal(brute[i].Score, hits[i].Score, 1e-6);
            }

            var kth = brute[^1].Score;
            // the same facts, except where a score ties the 50th within float rounding
            Assert.Empty(
                brute.Where(b => b.Score > kth + 1e-6).Select(b => b.FactId).Except(hits.Select(h => h.FactId)));
        }
    }

    private static float Dot(float[] a, ReadOnlySpan<float> b)
    {
        var s = 0f;
        for (var i = 0; i < a.Length; i++)
            s += a[i] * b[i];
        return s;
    }

    [Fact]
    public async Task Rebuild_WhenEmbeddingsNewer()
    {
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        store.Vectors.Add(new StoredVector(1, 1, new float[] { 1, 0 }));
        using var index = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        Assert.Equal([1L], (await index.SearchAsync(new float[] { 1, 0 }, 5, None)).Select(h => h.FactId));
        await index.SearchAsync(new float[] { 1, 0 }, 5, None);
        Assert.Equal(1, store.AllCalls);
        store.Vectors.Add(new StoredVector(2, 1, new float[] { 0, 1 }));
        store.Newest = DateTimeOffset.FromUnixTimeMilliseconds(2);
        Assert.Equal([2L, 1L], (await index.SearchAsync(new[] { 0.1f, 1 }, 5, None)).Select(h => h.FactId));
        Assert.Equal(2, store.AllCalls);
        using var again = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        await again.SearchAsync(new float[] { 1, 0 }, 5, None);
        Assert.Equal(2, store.AllCalls);
        Assert.Single(Files());
    }

    [Fact]
    public async Task Invalidate_Rebuilds()
    {
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        store.Vectors.Add(new StoredVector(1, 1, new float[] { 1, 0 }));
        using var index = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        await index.SearchAsync(new float[] { 1, 0 }, 5, None);
        store.Vectors.Add(new StoredVector(2, 1, new float[] { 0, 1 })); // same stamp: only an invalidation shows it
        index.Invalidate();
        Assert.Equal(2, (await index.SearchAsync(new float[] { 1, 0 }, 5, None)).Count);
    }

    [Fact]
    public async Task Invalidate_DuringBuild_NextSearchBuildsAgain()
    {
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        store.Vectors.Add(new StoredVector(1, 1, new float[] { 1, 0 }));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.BeforeAll = async () =>
        {
            store.BeforeAll = null;
            entered.SetResult();
            await release.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
        };
        using var index = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        var first = index.SearchAsync(new float[] { 1, 0 }, 5, None);
        await entered.Task.WaitAsync(TestTimeouts.Hang, None);
        store.Vectors.Add(new StoredVector(2, 1,
            new float[] { 0, 1 }));
        index.Invalidate();
        release.SetResult();
        Assert.Single(await first);
        Assert.Equal([1L, 2L], (await index.SearchAsync(new[] { 1, 0.5f }, 5, None)).Select(h => h.FactId));
    }

    [Fact]
    public async Task Invalidate_WhileSearching_NoError()
    {
        var rng = new Random(3);
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        // every search after an invalidation builds and maps a new file: rows past the rescore window (50) keep the int8 selection in
        // play, a few hundred keep each build short; the invalidator spins for the whole run, so every search overlaps invalidations
        for (var i = 0; i < 300; i++)
            store.Vectors.Add(new StoredVector(i + 1, 1, Random(rng, 64)));
        using var index = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        var query = Random(rng, 64);
        await index.SearchAsync(query, 10, None);
        using var stop = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var invalidator = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                index.Invalidate();
                started.TrySetResult();
                await Task.Yield();
            }
        }, None);
        await started
            .Task; // the searches begin after an invalidation, so at least one rebuilds; under load they could finish first
        var searches = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            for (var i = 0; i < 20; i++)
                Assert.Equal(10, (await index.SearchAsync(query, 10, None)).Count);
        }, None)).ToList();
        await Task.WhenAll(searches);
        await stop.CancelAsync();
        await invalidator;
        Assert.True(store.AllCalls > 1);
    }

    [Fact]
    public async Task UnmapAfterIdle()
    {
        var time = new FakeTimeProvider();
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        store.Vectors.Add(new StoredVector(1, 1, new float[] { 1, 0 }));
        using var index = new Int8VectorIndex(store, "m", _dir, time);
        await index.SearchAsync(new float[] { 1, 0 }, 5, None);
        Assert.True(index.IsMapped);
        time.Advance(TimeSpan.FromMinutes(9));
        Assert.True(index.IsMapped);
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.False(index.IsMapped);
        Assert.Single(await index.SearchAsync(new float[] { 1, 0 }, 5, None));
    }

    [Fact]
    public async Task NegativeLargestValue_QuantisedRight()
    {
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        store.Vectors.Add(new StoredVector(1, 1, new[] { -0.9f, 0.1f }));
        store.Vectors.Add(new StoredVector(2, 1, new[] { 0.5f, 0.5f }));
        using var index = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        Assert.Equal(1L, (await index.SearchAsync(new float[] { -1, 0 }, 1, None))[0].FactId);
    }

    /// <summary>Checks the quantisation directly (the test above re-scores every row): a largest magnitude that is negative must still map to -127.</summary>
    [Fact]
    public void Quantise_NegativeLargestValue_ScaleFromItsMagnitude()
    {
        var v = new[] { -0.9f, 0.1f, 0.45f };
        var (values, scale, error) = Int8VectorIndex.Quantise(v);
        Assert.Equal(0.9f / 127, scale, 1e-7f);
        Assert.Equal(new sbyte[] { -127, 14, 64 }, values);
        var residual = MathF.Sqrt(v.Select((x, j) => (x - values[j] * scale) * (x - values[j] * scale)).Sum());
        Assert.InRange(error, residual, residual + 1e-5f);
        var zero = Int8VectorIndex.Quantise(new float[] { 0, 0 });
        Assert.Equal(new sbyte[] { 0, 0 }, zero.Values);
        Assert.Equal((1f, 1e-6f), (zero.Scale, zero.Error));
    }

    [Fact]
    public async Task Empty_And_BadInput()
    {
        var store = new Store();
        using var index = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        Assert.Empty(await index.SearchAsync(new float[] { 1, 0 }, 5, None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => index.SearchAsync(new float[] { 1, 0 }, 51, None));
        store.Vectors.Add(new StoredVector(1, 1, new float[] { 1, 0, 0 }));
        store.Newest = DateTimeOffset.FromUnixTimeMilliseconds(5);
        await Assert.ThrowsAsync<ArgumentException>(() => index.SearchAsync(new float[] { 1, 0 }, 5, None));
    }

    /// <summary>A short, half-written (the header is written last) or absurd file is never trusted: it is deleted and the matrix rebuilt.</summary>
    [Theory]
    [InlineData("truncated")]
    [InlineData("no-magic")]
    [InlineData("huge-count")]
    [InlineData("negative-count")]
    [InlineData("empty")]
    public async Task CorruptFile_Rebuilt(string damage)
    {
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        store.Vectors.Add(new StoredVector(1, 1, new float[] { 1, 0 }));
        store.Vectors.Add(new StoredVector(2, 1, new float[] { 0, 1 }));
        using (var first = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider()))
        {
            await first.SearchAsync(new float[] { 1, 0 }, 5, None);
        }

        var file = Assert.Single(Files());
        var bytes = await File.ReadAllBytesAsync(file, None);
        switch (damage)
        {
            case "truncated":
                bytes = bytes[..^5];
                break;
            case "no-magic":
                Array.Clear(bytes, 0, 8);
                break;
            case "huge-count":
                BitConverter.GetBytes(int.MaxValue).CopyTo(bytes, 12);
                break;
            case "negative-count":
                BitConverter.GetBytes(-2).CopyTo(bytes, 12);
                break;
            default:
                bytes = [];
                break;
        }

        await File.WriteAllBytesAsync(file, bytes, None);
        await File.WriteAllBytesAsync(Path.Combine(VectorsDir, Path.GetFileName(file).Split('.')[0] + ".0123456789ab.tmp"),
            [1, 2, 3], None);
        using var index = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        Assert.Equal([1L, 2L], (await index.SearchAsync(new[] { 1, 0.5f }, 5, None)).Select(h => h.FactId));
        Assert.Equal(2, store.AllCalls);
        Assert.DoesNotContain(file, Files(), StringComparer.Ordinal);
        Assert.Single(Files());
        Assert.Single(Files("*.tmp")); // a young temporary file may be another instance's build: kept
    }

    [Fact]
    public async Task TwoInstances_OneDirectory()
    {
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        store.Vectors.Add(new StoredVector(1, 1, new float[] { 1, 0 }));
        using var a = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        using var b = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        Assert.Single(await a.SearchAsync(new float[] { 1, 0 }, 5, None));
        Assert.Single(await b.SearchAsync(new float[] { 1, 0 }, 5, None));
        Assert.Equal(1, store.AllCalls);
        store.Vectors.Add(new StoredVector(2, 1, new float[] { 0, 1 }));
        store.Newest = DateTimeOffset.FromUnixTimeMilliseconds(2);
        Assert.Equal(2,
            (await b.SearchAsync(new float[] { 1, 0 }, 5, None)).Count);
        Assert.Equal(2, (await a.SearchAsync(new float[] { 1, 0 }, 5, None)).Count);
        Assert.Equal(2, store.AllCalls);
        Assert.Single(Files());
        a.Invalidate();
        b.Invalidate();
        var both = await Task.WhenAll(a.SearchAsync(new float[] { 1, 0 }, 5, None),
            b.SearchAsync(new float[] { 1, 0 }, 5, None));
        Assert.All(both, hits => Assert.Equal([1L, 2L], hits.Select(h => h.FactId)));
    }

    [Fact]
    public async Task ModelNames_ThatSanitiseAlike_DoNotShareFiles()
    {
        Assert.NotEqual(Int8VectorIndex.StemOf("a/b"), Int8VectorIndex.StemOf("a_b"), StringComparer.Ordinal);
        var one = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        one.Vectors.Add(new StoredVector(1, 1, new float[] { 1, 0 }));
        var two = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        two.Vectors.Add(new StoredVector(7, 1, new float[] { 1, 0 }));
        using var a = new Int8VectorIndex(one, "a/b", _dir, new FakeTimeProvider());
        using var b = new Int8VectorIndex(two, "a_b", _dir, new FakeTimeProvider());
        Assert.Equal(1L, (await a.SearchAsync(new float[] { 1, 0 }, 1, None))[0].FactId);
        Assert.Equal(7L, (await b.SearchAsync(new float[] { 1, 0 }, 1, None))[0].FactId);
        Assert.Equal(2, Files().Length);
    }

    [Fact]
    public async Task Dispose_ThenSearchOrTick()
    {
        var time = new FakeTimeProvider();
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        store.Vectors.Add(new StoredVector(1, 1, new float[] { 1, 0 }));
        var index = new Int8VectorIndex(store, "m", _dir, time);
        await index.SearchAsync(new float[] { 1, 0 }, 5, None);
        index.Dispose();
        index.Dispose();
        Assert.False(index.IsMapped);
        time.Advance(TimeSpan.FromMinutes(30));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => index.SearchAsync(new float[] { 1, 0 }, 5, None));
    }

    [Fact]
    public void ErrorBound_IsAtLeastTheDotProductError()
    {
        var rng = new Random(5);
        for (var i = 0; i < 200; i++)
        {
            var v = Random(rng, 384);
            var q = Random(rng, 384);
            var (values, scale, error) = Int8VectorIndex.Quantise(v);
            var approx = TensorPrimitives.Dot(q, values.Select(x => x * scale).ToArray());
            Assert.True(MathF.Abs(TensorPrimitives.Dot(q, v) - approx) <= error, $"row {i}");
        }
    }

    [Fact]
    public async Task OrgScopedSearch_NotStarvedByAnotherOrg()
    {
        var rng = new Random(14);
        var center = Random(rng, 64);
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        for (var i = 0; i < 200; i++) // organisation 1: close to the query
            store.Vectors.Add(new StoredVector(store.Vectors.Count + 1, 1, Near(rng, center, 0.05f)));
        for (var i = 0; i < 300; i++) // organisation 2: far
            store.Vectors.Add(new StoredVector(store.Vectors.Count + 1, 2, Random(rng, 64)));
        using var index = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        var query = Near(rng, center, 0.05f);
        var global = await index.SearchAsync(query, 50, None);
        Assert.All(global, h => Assert.True(h.FactId <= 200));
        var scoped = await index.SearchAsync(query, 50, [2L], None);
        var expected = store.Vectors.Where(v => v.OrgId == 2).Select(v => (v.FactId, Score: DotD(query, v.Vector.Span)))
            .OrderByDescending(x => x.Score).Take(50).ToList();
        Assert.Equal(expected.Select(x => x.FactId), scoped.Select(h => h.FactId));
        Assert.Equal(global.Select(h => h.FactId),
            (await index.SearchAsync(query, 50, null, None)).Select(h => h.FactId));
        Assert.Equal(global.Select(h => h.FactId),
            (await index.SearchAsync(query, 50, [1L, 2L], None)).Select(h => h.FactId));
        Assert.Empty(await index.SearchAsync(query, 5, [3L], None));
        Assert.Empty(await index.SearchAsync(query, 5, Array.Empty<long>(), None));
        Assert.Equal(3, (await index.SearchAsync(query, 3, [2L], None)).Count);
    }

    [Fact]
    public async Task FirstFormatFiles_Deleted()
    {
        Directory.CreateDirectory(VectorsDir);
        foreach (var ext in new[] { ".i8", ".f32", ".ids" })
            await File.WriteAllBytesAsync(Path.Combine(VectorsDir, "fake-model-1" + ext), [1, 2, 3], None);
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        store.Vectors.Add(new StoredVector(1, 1, new float[] { 1, 0 }));
        using var index = new Int8VectorIndex(store, "fake-model-1", _dir, new FakeTimeProvider());
        await index.SearchAsync(new float[] { 1, 0 }, 5, None);
        Assert.Equal([Files().Single()], Directory.GetFiles(VectorsDir));
    }

    [Fact]
    public async Task Dispose_WhileASearchWaits()
    {
        var store = new Store { Newest = DateTimeOffset.FromUnixTimeMilliseconds(1) };
        store.Vectors.Add(new StoredVector(1, 1, new float[] { 1, 0 }));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.BeforeAll = async () =>
        {
            store.BeforeAll = null;
            entered.SetResult();
            await release.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
        };
        using var index = new Int8VectorIndex(store, "m", _dir, new FakeTimeProvider());
        var holding = index.SearchAsync(new float[] { 1, 0 }, 5, None);
        await entered.Task.WaitAsync(TestTimeouts.Hang, None);
        var waiting = index.SearchAsync(new float[] { 1, 0 }, 5, None);
        var disposing = Task.Run(index.Dispose, None);
        // Dispose has set its flag once a new search is refused at the door
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));
                await index.SearchAsync(new float[] { 1, 0 }, 5, cts.Token);
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (OperationCanceledException) when (DateTime.UtcNow < deadline)
            {
            }

        release.SetResult();
        Assert.Single(await holding);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting.WaitAsync(TestTimeouts.Hang, CancellationToken.None));
        await disposing.WaitAsync(TestTimeouts.Hang, None);
        Assert.False(index.IsMapped);
    }

    /// <summary>
    ///     An in-memory store: vectors and the time of the newest. Its version follows <see cref="Newest" /> only, so a test
    ///     decides
    ///     when the store looks changed; <see cref="BeforeAll" /> runs inside <see cref="AllAsync" /> after the vectors are
    ///     read.
    /// </summary>
    private sealed class Store : IFactEmbeddingStore
    {
        private int _allCalls;

        public List<StoredVector> Vectors { get; } = [];
        public DateTimeOffset? Newest { get; set; }
        public int AllCalls => Volatile.Read(ref _allCalls);
        public Func<Task>? BeforeAll { get; set; }

        public Task<IReadOnlyList<PendingEmbedding>> PendingAsync(string model, int limit, CancellationToken ct)
        {
            return Task.FromResult<IReadOnlyList<PendingEmbedding>>([]);
        }

        public Task SaveAsync(string model,
            IReadOnlyList<(PendingEmbedding Fact, ReadOnlyMemory<float> Vector)> vectors, ChangeContext ctx,
            CancellationToken ct)
        {
            return Task.CompletedTask;
        }

        public Task SkipAsync(string model, IReadOnlyList<PendingEmbedding> facts, ChangeContext ctx,
            CancellationToken ct)
        {
            return Task.CompletedTask;
        }

        public async Task<IReadOnlyList<StoredVector>> AllAsync(string model, CancellationToken ct)
        {
            Interlocked.Increment(ref _allCalls);
            IReadOnlyList<StoredVector> snapshot;
            lock (Vectors)
            {
                snapshot = [.. Vectors];
            }

            if (BeforeAll is { } hook)
                await hook();
            return snapshot;
        }

        public Task<DateTimeOffset?> NewestAsync(string model, CancellationToken ct)
        {
            return Task.FromResult(Newest);
        }

        public Task<EmbeddingVersion> VersionAsync(string model, CancellationToken ct)
        {
            return Task.FromResult(new EmbeddingVersion(Newest, 0, 0));
        }
    }
}