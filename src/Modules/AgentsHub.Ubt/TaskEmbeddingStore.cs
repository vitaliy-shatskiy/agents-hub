using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Ubt;

/// <summary>A live task whose vector is missing or stale.</summary>
public sealed record PendingTaskText(long TaskId, string Text, string TextHash);

public sealed record TaskVector(long TaskId, long ProjectId, ReadOnlyMemory<float> Vector);

public sealed record TaskText(long Id, long ProjectId, string DisplayId, string Title, ItemStatus Status, string Text);

/// <summary>Equal versions mean the same vectors.</summary>
public sealed record TaskVectorVersion(DateTimeOffset? Newest, int Rows);

/// <summary>The task vectors' rows and the reads of the duplicate check; only live tasks are embedded. Derived rows, not in the change log.</summary>
public sealed class TaskEmbeddingStore
{
    private static readonly ItemStatus[] Live = [.. Enum.GetValues<ItemStatus>().Where(IsLive)];
    private readonly HubReader _reader;
    private readonly HubWriter _writer;

    public TaskEmbeddingStore(HubWriter writer, HubReader reader)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
        _reader = reader;
        writer.Register<UbtDbContext>(o => new UbtDbContext(o));
    }

    /// <summary>A task a new one may still repeat: any status but done and dropped.</summary>
    public static bool IsLive(ItemStatus s)
    {
        return s is ItemStatus.Open or ItemStatus.InProgress or ItemStatus.Waiting or ItemStatus.Deferred
            or ItemStatus.Watch;
    }

    /// <summary>The title, then the description on its own lines.</summary>
    public static string EmbeddingText(string title, string? description)
    {
        return string.IsNullOrWhiteSpace(description) ? title : title + "\n" + description;
    }

    public static string Hash(string text)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>Live tasks with no vector for <paramref name="model"/> or a stale one, oldest first.</summary>
    public Task<IReadOnlyList<PendingTaskText>> PendingAsync(string model, int limit, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        return PendingCoreAsync(model, limit, null, ct);
    }

    private Task<IReadOnlyList<PendingTaskText>> PendingCoreAsync(string model, int limit, long? projectId,
        CancellationToken ct)
    {
        return _reader.ReadAsync<UbtDbContext, IReadOnlyList<PendingTaskText>>(async (db, c) =>
        {
            var rows = await (from t in db.Tasks.AsNoTracking()
                              where Live.Contains(t.Status) && (projectId == null || t.ProjectId == projectId)
                              join e in db.TaskEmbeddings.Where(e => e.Model == model) on t.Id equals e.TaskId into es
                              from e in es.DefaultIfEmpty()
                              orderby t.Id
                              select new
                              {
                                  t.Id,
                                  t.Title,
                                  t.Description,
                                  Hash = e == null ? null : e.TextHash,
                                  Intact = e == null || (e.Dimensions == 0 && e.Vector.Length == 0) ||
                                           (e.Dimensions > 0 && e.Vector.Length == e.Dimensions * sizeof(float))
                              }).ToListAsync(c).ConfigureAwait(false);
            var pending = new List<PendingTaskText>();
            foreach (var r in rows)
            {
                var text = EmbeddingText(r.Title, r.Description);
                var hash = Hash(text);
                if (r.Hash != hash || !r.Intact)
                    pending.Add(new PendingTaskText(r.Id, text, hash));
                if (pending.Count == limit)
                    break;
            }

            return pending;
        }, ct);
    }

    public Task SaveAsync(string model, IReadOnlyList<(PendingTaskText Task, ReadOnlyMemory<float> Vector)> vectors,
        ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(vectors);
        return UpsertAsync(model, [.. vectors.Select(v => (v.Task, v.Vector.Length, ToBytes(v.Vector.Span)))], ctx, ct);
    }

    /// <summary>Records a row with no vector, so the task is not retried until its text changes.</summary>
    public Task SkipAsync(string model, IReadOnlyList<PendingTaskText> tasks, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        return UpsertAsync(model, [.. tasks.Select(t => (t, 0, Array.Empty<byte>()))], ctx, ct);
    }

    private Task UpsertAsync(string model, IReadOnlyList<(PendingTaskText Task, int Dimensions, byte[] Bytes)> rows,
        ChangeContext ctx, CancellationToken ct)
    {
        if (rows.Count == 0)
            return Task.CompletedTask;
        return _writer.WriteAsync(ctx, async (s, c) =>
        {
            var db = s.Db<UbtDbContext>();
            var ids = rows.Select(v => v.Task.TaskId).ToList();
            var existing = await db.TaskEmbeddings.Where(e => e.Model == model && ids.Contains(e.TaskId))
                .ToDictionaryAsync(e => e.TaskId, c).ConfigureAwait(false);
            foreach (var (task, dimensions, bytes) in rows)
            {
                if (!existing.TryGetValue(task.TaskId, out var row))
                {
                    row = new TaskEmbedding { TaskId = task.TaskId, Model = model };
                    db.TaskEmbeddings.Add(row);
                    existing[task.TaskId] = row;
                }

                (row.Dimensions, row.Vector, row.TextHash, row.EmbeddedAt) = (dimensions, bytes, task.TextHash, s.Now);
            }

            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct);
    }

    public Task<IReadOnlyList<TaskVector>> AllAsync(string model, CancellationToken ct)
    {
        return _reader.ReadAsync<UbtDbContext, IReadOnlyList<TaskVector>>(async (db, c) =>
        {
            var rows = await (from e in db.TaskEmbeddings.AsNoTracking()
                              where e.Model == model && e.Dimensions > 0 && e.Vector.Length == e.Dimensions * sizeof(float)
                              join t in db.Tasks on e.TaskId equals t.Id
                              orderby e.TaskId
                              select new { e.TaskId, t.ProjectId, e.Vector }).ToListAsync(c).ConfigureAwait(false);
            return [.. rows.Select(r => new TaskVector(r.TaskId, r.ProjectId, FromBytes(r.Vector)))];
        }, ct);
    }

    /// <summary>Read from the vector rows alone: enough to key a cache, since a task's project never changes.</summary>
    public Task<TaskVectorVersion> VersionAsync(string model, CancellationToken ct)
    {
        return _reader.ReadAsync<UbtDbContext, TaskVectorVersion>(async (db, c) =>
        {
            var rows = db.TaskEmbeddings.Where(e => e.Model == model);
            var newest = await rows.MaxAsync(e => (DateTimeOffset?)e.EmbeddedAt, c).ConfigureAwait(false);
            return newest is null
                ? new TaskVectorVersion(null, 0)
                : new TaskVectorVersion(newest, await rows.CountAsync(c).ConfigureAwait(false));
        }, ct);
    }

    public async Task<int> UnembeddedAsync(string model, long projectId, CancellationToken ct)
    {
        return (await PendingCoreAsync(model, int.MaxValue, projectId, ct).ConfigureAwait(false)).Count;
    }

    public Task<IReadOnlyList<TaskText>> TasksAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return _reader.ReadAsync<UbtDbContext, IReadOnlyList<TaskText>>(async (db, c) =>
        {
            var rows = await (from t in db.Tasks.AsNoTracking()
                              where ids.Contains(t.Id)
                              join p in db.Projects on t.ProjectId equals p.Id
                              select new { t.Id, t.ProjectId, p.Key, t.Number, t.Title, t.Status, t.Description }).ToListAsync(c)
                .ConfigureAwait(false);
            return
            [
                .. rows.Select(r => new TaskText(r.Id, r.ProjectId, $"{r.Key}-{r.Number}", r.Title, r.Status,
                    EmbeddingText(r.Title, r.Description)))
            ];
        }, ct);
    }

    public Task<IReadOnlyList<string>> LiveTextsAsync(long projectId, CancellationToken ct)
    {
        return _reader.ReadAsync<UbtDbContext, IReadOnlyList<string>>(async (db, c) =>
        [
            .. (await db.Tasks.AsNoTracking().Where(t => t.ProjectId == projectId && Live.Contains(t.Status))
                .Select(t => new { t.Title, t.Description })
                .ToListAsync(c).ConfigureAwait(false)).Select(t => EmbeddingText(t.Title, t.Description))
        ], ct);
    }

    public Task<long?> ProjectIdAsync(string projectKey, CancellationToken ct)
    {
        return _reader.ReadAsync<UbtDbContext, long?>(async (db, c) =>
            await db.Projects.Where(p => p.Key == projectKey).Select(p => (long?)p.Id).SingleOrDefaultAsync(c)
                .ConfigureAwait(false), ct);
    }

    // the BLOB is float32 little-endian (TaskEmbedding.Vector); a big-endian host would read it scrambled
    private static byte[] ToBytes(ReadOnlySpan<float> v)
    {
        return LittleEndian(MemoryMarshal.AsBytes(v).ToArray());
    }

    private static ReadOnlyMemory<float> FromBytes(byte[] bytes)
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