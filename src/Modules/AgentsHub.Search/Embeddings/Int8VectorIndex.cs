using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AgentsHub.Memory;

namespace AgentsHub.Search.Embeddings;

/// <summary>
/// Exact search over the stored vectors (D70): an int8-quantised matrix in a memory-mapped file under <c>&lt;dir&gt;/vectors</c>.
/// </summary>
/// <remarks>
/// The best int8 rows, and every row whose error bound could still reach the k-th score, are re-scored in float32, so the top k
/// equal a float32 brute force. Each build writes a new file under a unique name with the header last, so a mapped file is never
/// replaced and a torn write is never trusted. Mapped on first use, unmapped when idle.
/// </remarks>
public sealed class Int8VectorIndex : IVectorIndex, IDisposable
{
    private const int Rescore = 50;
    private const int MaxK = 50;
    private const long Magic = 0x32_56_48_41; // "AHV2"
    private const int Format = 2;
    private const int Header = 64;
    private const string Extension = ".ahv";
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan StaleTemp = TimeSpan.FromHours(1);

    private static readonly EnumerationOptions Listing = new()
    { MatchType = MatchType.Simple, IgnoreInaccessible = true, RecurseSubdirectories = false };

    private readonly string _directory;

    // the gate is never disposed: a search woken by Dispose's release must still release it, and SemaphoreSlim holds no handle
    // unless AvailableWaitHandle is read, which this class never does (CA2213)
    [SuppressMessage("Usage", "CA2213", Justification = "never disposed on purpose, see the comment")]
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly ITimer _idleTimer;
    private readonly string _model;
    private readonly string _stem;

    private readonly IFactEmbeddingStore _store;

    private readonly TimeProvider _time;
    private int _disposed;
    private long _generation;

    private long _lastUseTicks; // UtcTicks: the idle timer reads it outside the gate, so it must not tear

    private bool _legacyDeleted;

    // CA2213: the field is disposed through Unmap's Interlocked.Exchange
    [SuppressMessage("Usage", "CA2213", Justification = "disposed in Unmap, which Dispose calls")]
    private Mapped? _mapped;

    private long _seenGeneration;

    /// <param name="directory">The hub's data directory; the files go to its <c>vectors</c> subdirectory.</param>
    public Int8VectorIndex(IFactEmbeddingStore store, string model, string directory, TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentNullException.ThrowIfNull(time);
        if (!BitConverter.IsLittleEndian)
            throw new PlatformNotSupportedException("the vector files are little-endian; this host is big-endian");
        _store = store;
        _model = model;
        _directory = Path.Combine(directory, "vectors");
        _stem = StemOf(model);
        _time = time;
        _idleTimer = time.CreateTimer(_ => UnmapIfIdle(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    /// <summary>True while the matrix is mapped.</summary>
    public bool IsMapped => Volatile.Read(ref _mapped) is not null;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _idleTimer.Dispose();
        _gate.Wait();
        try
        {
            Unmap();
        }
        finally
        {
            _gate.Release(); // a search woken by this release sees the flag and throws ObjectDisposedException, mapping nothing
        }
    }

    public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct)
    {
        return SearchAsync(query, k, null, ct);
    }

    public async Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k,
        IReadOnlyCollection<long>? orgIds, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (k is < 1 or > MaxK)
            throw new ArgumentOutOfRangeException(nameof(k), $"k must be 1..{MaxK}");
        if (orgIds is { Count: 0 })
            return [];
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0,
                this); // disposed while this search waited
            var m = await EnsureAsync(ct).ConfigureAwait(false);
            Interlocked.Exchange(ref _lastUseTicks, _time.GetUtcNow().UtcTicks);
            if (m.Count == 0)
                return [];
            if (query.Length != m.Dimensions)
                throw new ArgumentException($"the query has {query.Length} values; the index holds {m.Dimensions}",
                    nameof(query));
            return m.Search(query.Span, k, Math.Max(Rescore, 4 * k),
                orgIds is null ? null : orgIds as IReadOnlySet<long> ?? orgIds.ToHashSet());
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The store's row count for this model: no build, no file, no mapping.</summary>
    public async Task<int> CountAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return (await _store.VersionAsync(_model, ct).ConfigureAwait(false)).Rows;
    }

    /// <summary>Takes no lock and never unmaps: a running search keeps its mapping.</summary>
    public void Invalidate()
    {
        Interlocked.Increment(ref _generation);
    }

    /// <summary>The model's name made file-safe plus a hash of the exact name, so <c>a/b</c> and <c>a_b</c> never share files.</summary>
    internal static string StemOf(string model)
    {
        return string.Concat(model.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_')) + "-"
            + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(model)))[..8];
    }

    private async Task<Mapped> EnsureAsync(CancellationToken ct)
    {
        var generation = Volatile.Read(ref _generation);
        var version = await _store.VersionAsync(_model, ct).ConfigureAwait(false);
        if (_mapped is { } current && current.Version == version && generation == _seenGeneration)
            return current;
        var next = (generation == _seenGeneration ? OpenExisting(version) : null) ??
                   await BuildAndMapAsync(version, ct).ConfigureAwait(false);
        var old = Interlocked.Exchange(ref _mapped, next);
        // an invalidation during the build leaves _generation ahead, so the next search builds again
        _seenGeneration = generation;
        if (!ReferenceEquals(old, next))
            old?.Dispose();
        DeleteOlderThan(next.Path);
        return next;
    }

    /// <summary>Newest first; files of the version that fail validation are deleted. Null when none is valid.</summary>
    private Mapped? OpenExisting(EmbeddingVersion version)
    {
        if (!Directory.Exists(_directory))
            return null;
        var prefix = $"{_stem}.{VersionKey(version)}.";
        var files = Directory.EnumerateFiles(_directory, prefix + "*" + Extension, Listing)
            .Where(f => Path.GetFileName(f).StartsWith(prefix, StringComparison.Ordinal) &&
                        f.EndsWith(Extension, StringComparison.Ordinal))
            .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        foreach (var file in files)
            try
            {
                return Map(file, version);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                TryDelete(file);
            }

        return null;
    }

    /// <summary>Builds and maps a new file; retries once, then gives up for this search only.</summary>
    private async Task<Mapped> BuildAndMapAsync(EmbeddingVersion version, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var file = await BuildAsync(version, ct).ConfigureAwait(false);
            try
            {
                return Map(file, version);
            }
            catch (Exception ex) when (attempt == 0 &&
                                       ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                TryDelete(file);
            }
        }
    }

    private async Task<string> BuildAsync(EmbeddingVersion version, CancellationToken ct)
    {
        var all = await _store.AllAsync(_model, ct).ConfigureAwait(false);
        // rows whose length differs from most rows are left out (a model whose size changed under the same name): one odd row must not
        // stop every search
        var dims = all.Count == 0
            ? 0
            : all.GroupBy(v => v.Vector.Length).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First()
                .Key;
        var vectors = all.Where(v => v.Vector.Length == dims).ToList();
        Directory.CreateDirectory(_directory);
        var build = Guid.NewGuid().ToString("N")[..12];
        var temp = Path.Combine(_directory, $"{_stem}.{build}.tmp");
        var final = Path.Combine(_directory, $"{_stem}.{VersionKey(version)}.{build}{Extension}");
        try
        {
            Write(temp, vectors, dims, version);
            File.Move(temp, final, false); // a name no other build uses: never replaces a file someone maps
            return final;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    private static void Write(string temp, IReadOnlyList<StoredVector> vectors, int dims, EmbeddingVersion version)
    {
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16))
        {
            using (var w = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                w.Write(new byte[Header]); // the magic stays 0 until everything else is on disk
                var quantised = new List<(sbyte[] Values, float Scale, float Error)>(vectors.Count);
                foreach (var v in vectors)
                    quantised.Add(Quantise(v.Vector.Span));
                foreach (var v in vectors)
                    w.Write(v.FactId);
                foreach (var v in vectors)
                    w.Write(v.OrgId);
                foreach (var q in quantised)
                    w.Write(q.Scale);
                foreach (var q in quantised)
                    w.Write(q.Error);
                foreach (var q in quantised)
                    w.Write(MemoryMarshal.AsBytes(q.Values.AsSpan()));
                w.Write(new byte[Layout.Padding(vectors.Count, dims)]);
                foreach (var v in vectors)
                    w.Write(MemoryMarshal.AsBytes(v.Vector.Span));
                w.Flush();
                stream.Flush(true);
                stream.Position = 0;
                w.Write(Magic);
                w.Write(Format);
                w.Write(vectors.Count);
                w.Write(dims);
                w.Write(0);
                w.Write(Ms(version.NewestEmbeddedAt));
                w.Write((long)version.RetiredFacts);
                w.Write(version.Rows);
                w.Flush();
            }

            stream.Flush(true);
        }
    }

    /// <remarks>Ownership of the mapped file and view moves to the returned object, which disposes them.</remarks>
    [SuppressMessage("Reliability", "CA2000",
        Justification = "ownership moves to Mapped; disposed on every failure path")]
    private static Mapped Map(string path, EmbeddingVersion version)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        MemoryMappedFile? file = null;
        MemoryMappedViewAccessor? view = null;
        try
        {
            int count, dims;
            using (var r = new BinaryReader(stream, Encoding.UTF8, true))
            {
                if (stream.Length < Header || r.ReadInt64() != Magic || r.ReadInt32() != Format)
                    throw new InvalidDataException($"{path} is not a complete vector matrix");
                (count, dims) = (r.ReadInt32(), r.ReadInt32());
                r.ReadInt32();
                var (embedded, retired, rows) = (r.ReadInt64(), r.ReadInt64(), r.ReadInt32());
                if (retired is < 0 or > int.MaxValue || new EmbeddingVersion(At(embedded), (int)retired, rows) !=
                                                     version
                                                     || count < 0 || dims < 0 || (count > 0 && dims == 0) ||
                                                     dims > 1 << 16)
                    throw new InvalidDataException($"{path} has a bad header");
                if (Layout.Length(count, dims) != stream.Length)
                    throw new InvalidDataException(
                        $"{path} has {stream.Length} bytes; its header says {Layout.Length(count, dims)}");
            }

            if (count == 0)
            {
                stream.Dispose();
                return new Mapped(path, version, null, null, 0, dims, [], [], [], []);
            }

            file = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read,
                HandleInheritability.None, false);
            view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            var layout = new Layout(count, dims);
            var ids = new long[count];
            var orgs = new long[count];
            var scales = new float[count];
            var errors = new float[count];
            view.ReadArray(Header, ids, 0, count);
            view.ReadArray(layout.Orgs, orgs, 0, count);
            view.ReadArray(layout.Scales, scales, 0, count);
            view.ReadArray(layout.Errors, errors, 0, count);
            return new Mapped(path, version, file, view, count, dims, ids, orgs, scales, errors);
        }
        catch
        {
            view?.Dispose();
            file?.Dispose();
            stream.Dispose();
            throw;
        }
    }

    /// <summary>The values, the scale that maps them back (v[j] ~ q[j] * scale) and an upper bound of |v - q * scale|.</summary>
    internal static (sbyte[] Values, float Scale, float Error) Quantise(ReadOnlySpan<float> v)
    {
        var max = v.Length == 0 ? 0 : TensorPrimitives.MaxMagnitude(v);
        var magnitude = Math.Abs(max); // MaxMagnitude returns the value itself, which may be negative
        var scale = magnitude > 0 ? magnitude / 127f : 1f;
        var q = new sbyte[v.Length];
        var error = 0d;
        for (var j = 0; j < v.Length; j++)
        {
            q[j] = (sbyte)Math.Clamp(MathF.Round(v[j] / scale), -127, 127);
            var d = v[j] - (double)q[j] * scale;
            error += d * d;
        }

        // rounded up a little: the bound must never be below the float error it stands for
        return (q, scale, (float)(Math.Sqrt(error) * 1.001 + 1e-6));
    }

    private void UnmapIfIdle()
    {
        if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _mapped) is null
                                              || _time.GetUtcNow().UtcTicks - Interlocked.Read(ref _lastUseTicks) <
                                              Idle.Ticks || !_gate.Wait(0))
            return;
        try
        {
            Unmap();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Unmap()
    {
        Interlocked.Exchange(ref _mapped, null)?.Dispose();
    }

    /// <summary>
    /// Deletes this model's older files, legacy files and temporary files over an hour old (a younger one may be another instance's
    /// build in progress). A file that cannot be deleted is left for later.
    /// </summary>
    private void DeleteOlderThan(string current)
    {
        try
        {
            var since = File.GetLastWriteTimeUtc(current);
            foreach (var file in Directory.EnumerateFiles(_directory, _stem + ".*", Listing))
            {
                if (!Path.GetFileName(file).StartsWith(_stem + ".", StringComparison.Ordinal) ||
                    string.Equals(file, current, StringComparison.Ordinal))
                    continue;
                if (file.EndsWith(".tmp", StringComparison.Ordinal)
                        ? _time.GetUtcNow().UtcDateTime - File.GetLastWriteTimeUtc(file) > StaleTemp
                        : file.EndsWith(Extension, StringComparison.Ordinal) && File.GetLastWriteTimeUtc(file) < since)
                    TryDelete(file);
            }

            if (!_legacyDeleted)
            {
                // files of the first format, which no build reads
                var legacy = Path.Combine(_directory,
                    string.Concat(_model.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' ? c : '_')));
                foreach (var ext in new[] { ".i8", ".f32", ".ids" })
                    TryDelete(legacy + ext);
                _legacyDeleted = true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // cleaning up is best effort; the next switch tries again
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // mapped or opened elsewhere (Windows): left for a later cleanup
        }
    }

    private static string VersionKey(EmbeddingVersion v)
    {
        return string.Create(CultureInfo.InvariantCulture,
            $"{Ms(v.NewestEmbeddedAt):x}-{v.RetiredFacts:x}-{v.Rows:x}");
    }

    private static long Ms(DateTimeOffset? at)
    {
        return at?.ToUnixTimeMilliseconds() ?? long.MinValue;
    }

    private static DateTimeOffset? At(long ms)
    {
        return ms == long.MinValue ? null : DateTimeOffset.FromUnixTimeMilliseconds(ms);
    }

    /// <summary>
    /// File sections in order: header, fact ids (int64), organisation ids (int64), scales (float), error bounds (float), int8 rows,
    /// padding to 8, float32 rows.
    /// </summary>
    private readonly record struct Layout(int Count, int Dimensions)
    {
        public long Orgs => Header + (long)Count * sizeof(long);
        public long Scales => Orgs + (long)Count * sizeof(long);
        public long Errors => Scales + (long)Count * sizeof(float);
        public long Int8 => Errors + (long)Count * sizeof(float);
        public long Float32 => Int8 + (long)Count * Dimensions + Padding(Count, Dimensions);

        public static int Padding(int count, int dims)
        {
            return (int)((8 - ((long)count * dims % 8)) % 8);
        }

        public static long Length(int count, int dims)
        {
            return new Layout(count, dims).Float32 + ((long)count * dims * sizeof(float));
        }
    }

    private sealed class Mapped(
        string path,
        EmbeddingVersion version,
        MemoryMappedFile? file,
        MemoryMappedViewAccessor? view,
        int count,
        int dimensions,
        long[] ids,
        long[] orgs,
        float[] scales,
        float[] errors) : IDisposable
    {
        private const int ChunkBytes = 1 << 16;
        private readonly float _maxError = count == 0 ? 0 : TensorPrimitives.Max(errors);

        private readonly float _normBound =
            count == 0 ? 0 : Math.Max(1f, TensorPrimitives.Max(scales) * 127f * MathF.Sqrt(dimensions));

        public string Path { get; } = path;
        public EmbeddingVersion Version { get; } = version;
        public int Count { get; } = count;
        public int Dimensions { get; } = dimensions;

        public void Dispose()
        {
            view?.Dispose();
            file?.Dispose();
        }

        /// <param name="orgIds">Only rows of these organisations; null = every row.</param>
        public IReadOnlyList<VectorHit> Search(ReadOnlySpan<float> query, int k, int rescore,
            IReadOnlySet<long>? orgIds)
        {
            var layout = new Layout(Count, Dimensions);
            var approx = ArrayPool<float>.Shared.Rent(Count);
            var chunkRows = Math.Max(1, ChunkBytes / Dimensions);
            var chunk = ArrayPool<sbyte>.Shared.Rent(chunkRows * Dimensions);
            var widened = new float[Dimensions];
            try
            {
                // the query stays float32: only the stored rows are quantised, which halves the error of the first pass
                for (var first = 0; first < Count; first += chunkRows)
                {
                    var rows = Math.Min(chunkRows, Count - first);
                    view!.ReadArray(layout.Int8 + (long)first * Dimensions, chunk, 0, rows * Dimensions);
                    for (var r = 0; r < rows; r++)
                    {
                        if (orgIds is not null && !orgIds.Contains(orgs[first + r]))
                        {
                            approx[first + r] = float.NegativeInfinity; // out of scope: never kept, never re-scored
                            continue;
                        }

                        TensorPrimitives.ConvertTruncating(chunk.AsSpan(r * Dimensions, Dimensions), widened);
                        approx[first + r] = TensorPrimitives.Dot(query, widened) * scales[first + r];
                    }
                }

                // a bounded selection of the best `rescore` rows by the int8 score (min-heap: the root is the weakest kept)
                var keep = Math.Min(rescore, Count);
                var heap = new PriorityQueue<int, (float Score, int Row)>(keep, Weakest.Instance);
                for (var i = 0; i < Count; i++)
                {
                    if (float.IsNegativeInfinity(approx[i]))
                        continue;
                    if (heap.Count < keep)
                        heap.Enqueue(i, (approx[i], i));
                    else if (Weakest.Instance.Compare((approx[i], i), Peek(heap)) > 0)
                        heap.EnqueueDequeue(i, (approx[i], i));
                }

                if (heap.Count == 0)
                    return [];
                var floor = Peek(heap).Score;
                var scored = new Dictionary<int, float>(keep);
                var exact = new float[Dimensions];
                foreach (var (i, _) in heap.UnorderedItems)
                    scored[i] = Exact(layout, i, query, exact);
                if (heap.Count == keep && scored.Count < Count) // else every row in scope was re-scored
                {
                    // any row left out scores at most its int8 score plus |q| times its error bound; re-score those that could still
                    // reach the k-th exact score (near-duplicates crowd the first pass)
                    var kth = KthScore(scored.Values, k);
                    var qNorm = TensorPrimitives.Norm(query);
                    // float rounding of both dot products: about dims * 2^-24 * |q| * |v| each, |v| <= 127 * scale * sqrt(dims)
                    var slack = 4e-7f * Dimensions * qNorm * _normBound;
                    if (floor + qNorm * _maxError + slack >= kth)
                        for (var i = 0; i < Count; i++)
                            if (!float.IsNegativeInfinity(approx[i]) && !scored.ContainsKey(i) &&
                                approx[i] + qNorm * errors[i] + slack >= kth)
                                scored[i] = Exact(layout, i, query, exact);
                }

                return
                [
                    .. scored.Select(s => new VectorHit(ids[s.Key], s.Value)).OrderByDescending(h => h.Score)
                        .ThenBy(h => h.FactId).Take(k)
                ];
            }
            finally
            {
                ArrayPool<sbyte>.Shared.Return(chunk);
                ArrayPool<float>.Shared.Return(approx);
            }
        }

        private static (float Score, int Row) Peek(PriorityQueue<int, (float Score, int Row)> heap)
        {
            return heap.TryPeek(out _, out var p) ? p : (float.NegativeInfinity, int.MaxValue);
        }

        private static float KthScore(IEnumerable<float> scores, int k)
        {
            var sorted = scores.OrderByDescending(s => s).ToList();
            return sorted.Count >= k ? sorted[k - 1] : float.NegativeInfinity;
        }

        private float Exact(Layout layout, int row, ReadOnlySpan<float> query, float[] buffer)
        {
            view!.ReadArray(layout.Float32 + (long)row * Dimensions * sizeof(float), buffer, 0, Dimensions);
            return TensorPrimitives.Dot(query, buffer);
        }
    }

    /// <summary>Orders first-pass candidates weakest first: lower score, then the later row.</summary>
    private sealed class Weakest : IComparer<(float Score, int Row)>
    {
        public static Weakest Instance { get; } = new();

        public int Compare((float Score, int Row) x, (float Score, int Row) y)
        {
            var byScore = x.Score.CompareTo(y.Score);
            return byScore != 0 ? byScore : y.Row.CompareTo(x.Row);
        }
    }
}