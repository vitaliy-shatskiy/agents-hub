using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory;

/// <summary>The text a fact is embedded by, its hash and the <c>mem_FactEmbedding</c> rows. Derived, so not in the change log.</summary>
public sealed class FactEmbeddingStore : IFactEmbeddingStore
{
    private readonly HubReader _reader;
    private readonly HubWriter _writer;

    public FactEmbeddingStore(HubWriter writer, HubReader reader)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
        _reader = reader;
        writer.Register<MemoryDbContext>(o => new MemoryDbContext(o));
    }

    public Task<IReadOnlyList<PendingEmbedding>> PendingAsync(string model, int limit, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        return _reader.ReadAsync<MemoryDbContext, IReadOnlyList<PendingEmbedding>>(async (db, c) =>
        {
            var rows = await (from f in db.Facts
                              where f.ValidTo == null
                              join e in db.Embeddings.Where(e => e.Model == model) on f.Id equals e.FactId into es
                              from e in es.DefaultIfEmpty()
                              orderby f.Id
                              select new
                              {
                                  f.Id,
                                  f.Text,
                                  f.Why,
                                  f.HowToApply,
                                  Hash = e == null ? null : e.TextHash,
                                  Intact = e == null || (e.Dimensions == 0 && e.Vector.Length == 0) ||
                                           (e.Dimensions > 0 && e.Vector.Length == e.Dimensions * sizeof(float))
                              }).ToListAsync(c).ConfigureAwait(false);
            var pending = new List<PendingEmbedding>();
            foreach (var r in rows)
            {
                var text = EmbeddingText(r.Text, r.Why, r.HowToApply);
                var hash = Hash(text);
                if (r.Hash != hash || !r.Intact)
                    pending.Add(new PendingEmbedding(r.Id, text, hash));
                if (pending.Count == limit)
                    break;
            }

            return pending;
        }, ct);
    }

    public Task SaveAsync(string model, IReadOnlyList<(PendingEmbedding Fact, ReadOnlyMemory<float> Vector)> vectors,
        ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(vectors);
        return UpsertAsync(model, [.. vectors.Select(v => (v.Fact, v.Vector.Length, ToBytes(v.Vector.Span)))], ctx, ct);
    }

    public Task SkipAsync(string model, IReadOnlyList<PendingEmbedding> facts, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return UpsertAsync(model, [.. facts.Select(f => (f, 0, Array.Empty<byte>()))], ctx, ct);
    }

    public Task<IReadOnlyList<StoredVector>> AllAsync(string model, CancellationToken ct)
    {
        return _reader.ReadAsync<MemoryDbContext, IReadOnlyList<StoredVector>>(async (db, c) =>
        {
            var rows = await (from e in db.Embeddings
                              where e.Model == model && e.Dimensions > 0 && e.Vector.Length == e.Dimensions * sizeof(float)
                              join f in db.Facts on e.FactId equals f.Id
                              where f.ValidTo == null
                              orderby e.FactId
                              select new { e.FactId, f.OrgId, e.Vector }).ToListAsync(c).ConfigureAwait(false);
            return [.. rows.Select(r => new StoredVector(r.FactId, r.OrgId, FromBytes(r.Vector)))];
        }, ct);
    }

    public Task<DateTimeOffset?> NewestAsync(string model, CancellationToken ct)
    {
        return _reader.ReadAsync<MemoryDbContext, DateTimeOffset?>(async (db, c) =>
            await db.Embeddings.Where(e => e.Model == model).MaxAsync(e => (DateTimeOffset?)e.EmbeddedAt, c)
                .ConfigureAwait(false), ct);
    }

    // index seeks and covering scans only: a join of the rows with their facts was too slow to run on every search
    public Task<EmbeddingVersion> VersionAsync(string model, CancellationToken ct)
    {
        return _reader.ReadAsync<MemoryDbContext, EmbeddingVersion>(async (db, c) =>
        {
            var rows = db.Embeddings.Where(e => e.Model == model);
            var newest = await rows.MaxAsync(e => (DateTimeOffset?)e.EmbeddedAt, c).ConfigureAwait(false);
            if (newest is null)
                return EmbeddingVersion.None;
            // a count, not the newest ValidTo: an archived card's facts are imported closed at the file's time, which may lie ahead
            var retired = await db.Facts.CountAsync(f => f.ValidTo != null, c).ConfigureAwait(false);
            var count = await rows.CountAsync(c).ConfigureAwait(false);
            return new EmbeddingVersion(newest, retired, count);
        }, ct);
    }

    /// <summary>What a fact is embedded by: its text, then its why and how on their own lines when present.</summary>
    public static string EmbeddingText(string text, string? why, string? how)
    {
        return string.Join('\n', new[] { text, why, how }.Where(x => !string.IsNullOrEmpty(x)));
    }

    public static string Hash(string text)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private Task UpsertAsync(string model, IReadOnlyList<(PendingEmbedding Fact, int Dimensions, byte[] Bytes)> rows,
        ChangeContext ctx, CancellationToken ct)
    {
        if (rows.Count == 0)
            return Task.CompletedTask;
        return _writer.WriteAsync(ctx, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            var ids = rows.Select(v => v.Fact.FactId).ToList();
            var existing = await db.Embeddings.Where(e => e.Model == model && ids.Contains(e.FactId))
                .ToDictionaryAsync(e => e.FactId, c).ConfigureAwait(false);
            foreach (var (fact, dimensions, bytes) in rows)
            {
                if (!existing.TryGetValue(fact.FactId, out var row))
                {
                    row = new FactEmbedding { FactId = fact.FactId, Model = model };
                    db.Embeddings.Add(row);
                    existing[fact.FactId] = row;
                }

                (row.Dimensions, row.Vector, row.TextHash, row.EmbeddedAt) = (dimensions, bytes, fact.TextHash, s.Now);
            }

            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct);
    }

    // the BLOB is float32 little-endian (FactEmbedding.Vector); a big-endian host would read it scrambled
    private static byte[] ToBytes(ReadOnlySpan<float> v)
    {
        return LittleEndian(MemoryMarshal.AsBytes(v).ToArray());
    }

    internal static ReadOnlyMemory<float> FromBytes(byte[] bytes)
    {
        if (bytes.Length % sizeof(float) != 0)
            throw new InvalidDataException($"a vector of {bytes.Length} bytes is not float32 values");
        return MemoryMarshal.Cast<byte, float>(LittleEndian(bytes)).ToArray();
    }

    private static byte[] LittleEndian(byte[] bytes)
    {
        return BitConverter.IsLittleEndian
            ? bytes
            : throw new PlatformNotSupportedException(
                "the stored vectors are little-endian float32; this host is big-endian");
    }
}