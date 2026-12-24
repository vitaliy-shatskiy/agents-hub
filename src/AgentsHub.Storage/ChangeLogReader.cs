using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Metadata;

namespace AgentsHub.Storage;

/// <summary>One <c>log_Change</c> row. <c>After</c> is the entity's scalar properties as JSON (camelCase, column values).</summary>
/// <param name="WriteId">The write (transaction) the row belongs to; null on older rows and on schema-sync rows.</param>
public sealed record ChangeRow(
    long Seq,
    DateTimeOffset At,
    string Entity,
    long EntityId,
    string Op,
    string After,
    string? Changed,
    string? Session,
    string? Account,
    string? Model,
    string? Agent,
    long? Tokens,
    long? OrgId,
    long? ProjectId,
    long? WriteId = null);

public static partial class ChangeLogReader
{
    private const string Columns =
        "SELECT Seq, At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, WriteId FROM log_Change ";

    /// <summary>At most this many ids per <see cref="StatesAtAsync" /> call.</summary>
    public const int MaxStatesAt = 1000;

    private const string StatesAtSql = """
                                       SELECT l.Seq, l.At, l.Entity, l.EntityId, l.Op, l.After, l.Changed, l.Session, l.Account, l.Model, l.Agent, l.Tokens, l.OrgId, l.ProjectId, l.WriteId
                                       FROM log_Change l
                                       JOIN (SELECT EntityId, max(Seq) AS Seq FROM log_Change
                                             WHERE Entity = $entity AND At <= $at AND EntityId IN (SELECT value FROM json_each($ids))
                                             GROUP BY EntityId) m ON l.Seq = m.Seq
                                       ORDER BY l.EntityId
                                       """;

    private const string LatestPerEntitySql = """
                                              SELECT l.EntityId FROM log_Change l
                                              JOIN (SELECT EntityId, max(Seq) AS Seq FROM log_Change WHERE Entity = $entity GROUP BY EntityId) m ON l.Seq = m.Seq
                                              WHERE ($agent IS NULL OR ($not = 1 AND (l.Agent IS NULL OR l.Agent <> $agent)) OR ($not = 0 AND l.Agent = $agent))
                                                AND ($session IS NULL OR l.Session = $session)
                                              ORDER BY l.EntityId
                                              """;

    private const string RowsForSql = """
                                      SELECT Seq, At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, WriteId FROM log_Change
                                      WHERE Entity = $entity AND EntityId IN (SELECT value FROM json_each($ids))
                                        AND ($agent IS NULL OR ($not = 1 AND (Agent IS NULL OR Agent <> $agent)) OR ($not = 0 AND Agent = $agent))
                                        AND ($field IS NULL OR EXISTS (SELECT 1 FROM json_each(Changed) WHERE json_extract(value, '$.f') = $field))
                                        AND ($before IS NULL OR Seq < $before)
                                      ORDER BY Seq DESC LIMIT $limit
                                      """;

    private const string CountForSql = """
                                       SELECT count(*) FROM log_Change
                                       WHERE Entity = $entity AND EntityId IN (SELECT value FROM json_each($ids))
                                         AND ($agent IS NULL OR ($not = 1 AND (Agent IS NULL OR Agent <> $agent)) OR ($not = 0 AND Agent = $agent))
                                         AND ($field IS NULL OR EXISTS (SELECT 1 FROM json_each(Changed) WHERE json_extract(value, '$.f') = $field))
                                       """;

    private const string BetweenSql = """
                                      SELECT Seq, At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, WriteId FROM log_Change
                                      WHERE Seq > $after AND Seq <= $until AND Entity IN (SELECT value FROM json_each($entities))
                                      ORDER BY Seq LIMIT $limit
                                      """;

    private const string BeforeSql = """
                                     SELECT Seq, At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, WriteId FROM log_Change
                                     WHERE Entity IN (SELECT value FROM json_each($entities))
                                       AND ($projects IS NULL OR ProjectId IN (SELECT value FROM json_each($projects))
                                            OR (Entity = $alsoEntity AND EntityId IN (SELECT value FROM json_each($alsoIds))))
                                       AND ($before IS NULL OR Seq < $before)
                                       AND ($agent IS NULL OR ($not = 1 AND (Agent IS NULL OR Agent <> $agent)) OR ($not = 0 AND Agent = $agent))
                                     ORDER BY Seq DESC LIMIT $limit
                                     """;

    private const string ByWritesSql = """
                                       SELECT Seq, At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, WriteId FROM log_Change
                                       WHERE WriteId IN (SELECT value FROM json_each($writes))
                                       ORDER BY Seq
                                       """;

    private const string ProjectOriginsSql = """
                                             SELECT Seq, At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, WriteId FROM log_Change
                                             WHERE Seq IN (SELECT coalesce(
                                                 (SELECT min(Seq) FROM log_Change WHERE Entity = $entity AND EntityId = p.value AND Op = 'create'),
                                                 (SELECT min(Seq) FROM log_Change WHERE ProjectId = p.value))
                                               FROM json_each($ids) p)
                                             ORDER BY Seq
                                             """;

    /// <summary>Rows after <paramref name="afterSeq" /> in commit order, optionally of one project.</summary>
    /// <remarks>
    ///     Runs inside the connection's open transaction, if any: Microsoft.Data.Sqlite does not require
    ///     <c>SqliteCommand.Transaction</c>; pinned by ChangeLogTests.Reads_*.
    /// </remarks>
    public static Task<IReadOnlyList<ChangeRow>> SinceAsync(SqliteConnection c, long? projectId, long afterSeq,
        int limit, CancellationToken ct)
    {
        var cmd = Command(c, projectId is null
            ? Columns + "WHERE Seq > $after ORDER BY Seq LIMIT $limit"
            : Columns + "WHERE ProjectId = $project AND Seq > $after ORDER BY Seq LIMIT $limit");
        cmd.Parameters.AddWithValue("$after", afterSeq);
        cmd.Parameters.AddWithValue("$limit", limit);
        if (projectId is not null)
            cmd.Parameters.AddWithValue("$project", projectId);
        return ReadAsync(cmd, ct);
    }

    /// <summary>
    ///     The newest position in the log (0 when empty): a horizon that several reads of one capsule share, so none of them
    ///     passes a row another did not read.
    /// </summary>
    public static async Task<long> NewestSeqAsync(SqliteConnection c, CancellationToken ct)
    {
        using var cmd = Command(c, "SELECT coalesce(max(Seq), 0) FROM log_Change");
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    /// <summary>When each of <paramref name="sessions" /> last wrote a row; a session that never wrote one is absent.</summary>
    /// <remarks>yagni: one scan of the log (no index on <c>Session</c>) for an hourly job; index it at millions of rows.</remarks>
    public static async Task<IReadOnlyDictionary<string, DateTimeOffset>> LastWritesAsync(SqliteConnection c,
        IReadOnlyCollection<string> sessions,
        CancellationToken ct)
    {
        using var cmd = Command(c,
            "SELECT Session, max(At) FROM log_Change WHERE Session IN (SELECT value FROM json_each($sessions)) GROUP BY Session");
        cmd.Parameters.AddWithValue("$sessions", JsonSerializer.Serialize(sessions));
        using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var last = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
            last[r.GetString(0)] = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1));
        return last;
    }

    /// <summary>Whether a row after <paramref name="afterSeq" /> carries <paramref name="session" />.</summary>
    public static async Task<bool> WroteAfterAsync(SqliteConnection c, string session, long afterSeq,
        CancellationToken ct)
    {
        using var cmd = Command(c,
            "SELECT EXISTS (SELECT 1 FROM log_Change WHERE Seq > $after AND Session = $session)");
        cmd.Parameters.AddWithValue("$after", afterSeq);
        cmd.Parameters.AddWithValue("$session", session);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))! != 0;
    }

    /// <summary>The newest <paramref name="limit" /> rows of the project after <paramref name="afterSeq" />, newest first.</summary>
    public static Task<IReadOnlyList<ChangeRow>> LatestSinceAsync(SqliteConnection c, long projectId, long afterSeq,
        int limit, CancellationToken ct)
    {
        var cmd = Command(c, Columns + "WHERE ProjectId = $project AND Seq > $after ORDER BY Seq DESC LIMIT $limit");
        cmd.Parameters.AddWithValue("$project", projectId);
        cmd.Parameters.AddWithValue("$after", afterSeq);
        cmd.Parameters.AddWithValue("$limit", limit);
        return ReadAsync(cmd, ct);
    }

    /// <summary>The entity's last row written at or before <paramref name="at" />; null when it did not exist yet.</summary>
    public static async Task<ChangeRow?> LatestAtAsync(SqliteConnection c, string entity, long entityId,
        DateTimeOffset at, CancellationToken ct)
    {
        var cmd = Command(c,
            Columns + "WHERE Entity = $entity AND EntityId = $id AND At <= $at ORDER BY Seq DESC LIMIT 1");
        cmd.Parameters.AddWithValue("$entity", entity);
        cmd.Parameters.AddWithValue("$id", entityId);
        cmd.Parameters.AddWithValue("$at", at.ToUnixTimeMilliseconds());
        return (await ReadAsync(cmd, ct).ConfigureAwait(false)).SingleOrDefault();
    }

    /// <summary>
    ///     Per id, the entity's last row at or before <paramref name="at" />; an id that did not exist yet is left out. One
    ///     grouped statement over the <c>(Entity, EntityId, Seq)</c> index.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">More than <see cref="MaxStatesAt" /> ids.</exception>
    public static async Task<IReadOnlyDictionary<long, ChangeRow>> StatesAtAsync(SqliteConnection c, string entity,
        IReadOnlyCollection<long> entityIds,
        DateTimeOffset at, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entityIds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(entityIds.Count, MaxStatesAt);
        if (entityIds.Count == 0)
            return new Dictionary<long, ChangeRow>();
        var cmd = Command(c, StatesAtSql);
        cmd.Parameters.AddWithValue("$entity", entity);
        cmd.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(entityIds));
        cmd.Parameters.AddWithValue("$at", at.ToUnixTimeMilliseconds());
        return (await ReadAsync(cmd, ct).ConfigureAwait(false)).ToDictionary(r => r.EntityId);
    }

    /// <summary>The <c>create</c> rows of the given entities, in commit order.</summary>
    public static Task<IReadOnlyList<ChangeRow>> CreatesAsync(SqliteConnection c, string entity,
        IReadOnlyCollection<long> entityIds, CancellationToken ct)
    {
        var cmd = Command(c,
            Columns +
            "WHERE Entity = $entity AND Op = 'create' AND EntityId IN (SELECT value FROM json_each($ids)) ORDER BY Seq");
        cmd.Parameters.AddWithValue("$entity", entity);
        cmd.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(entityIds));
        return ReadAsync(cmd, ct);
    }

    /// <summary>
    ///     Ids of the entities whose newest row was written by <paramref name="agent" /> (with <paramref name="notAgent" />:
    ///     by anyone else, no agent included) and, when given, in <paramref name="session" />.
    /// </summary>
    public static Task<IReadOnlyList<long>> LatestPerEntityAsync(SqliteConnection c, string entity, string? agent,
        bool notAgent, string? session,
        CancellationToken ct)
    {
        var cmd = Command(c, LatestPerEntitySql);
        cmd.Parameters.AddWithValue("$entity", entity);
        cmd.Parameters.AddWithValue("$agent", (object?)agent ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$not", notAgent ? 1 : 0);
        cmd.Parameters.AddWithValue("$session", (object?)session ?? DBNull.Value);
        return IdsAsync(cmd, ct);
    }

    /// <summary>
    ///     Per project id: its <c>create</c> row as <paramref name="entity" />, else the oldest row of any entity in it; a
    ///     project with no row has none.
    /// </summary>
    public static Task<IReadOnlyList<ChangeRow>> ProjectOriginsAsync(SqliteConnection c, string entity,
        IReadOnlyCollection<long> projectIds,
        CancellationToken ct)
    {
        var cmd = Command(c, ProjectOriginsSql);
        cmd.Parameters.AddWithValue("$entity", entity);
        cmd.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(projectIds));
        return ReadAsync(cmd, ct);
    }

    /// <summary>Every row of the given writes, in commit order.</summary>
    public static Task<IReadOnlyList<ChangeRow>> ByWritesAsync(SqliteConnection c, IReadOnlyCollection<long> writeIds,
        CancellationToken ct)
    {
        var cmd = Command(c, ByWritesSql);
        cmd.Parameters.AddWithValue("$writes", JsonSerializer.Serialize(writeIds));
        return ReadAsync(cmd, ct);
    }

    /// <summary>
    ///     Rows of the named entities in (<paramref name="afterSeq" />, <paramref name="untilSeq" />], in commit order, at
    ///     most <paramref name="limit" />.
    /// </summary>
    public static Task<IReadOnlyList<ChangeRow>> BetweenAsync(SqliteConnection c, long afterSeq, long untilSeq,
        IReadOnlyCollection<string> entities, int limit,
        CancellationToken ct)
    {
        var cmd = Command(c, BetweenSql);
        cmd.Parameters.AddWithValue("$after", afterSeq);
        cmd.Parameters.AddWithValue("$until", untilSeq);
        cmd.Parameters.AddWithValue("$entities", JsonSerializer.Serialize(entities));
        cmd.Parameters.AddWithValue("$limit", limit);
        return ReadAsync(cmd, ct);
    }

    /// <summary>
    ///     Rows of the named entities and projects (null = any), newest first, before <paramref name="beforeSeq" />, at most
    ///     <paramref name="limit" />; <paramref name="agent" /> and <paramref name="notAgent" /> as in
    ///     <see cref="RowsForAsync" />. With projects, rows of <paramref name="also" /> count too (a link into a project
    ///     carries its From task's project).
    /// </summary>
    public static Task<IReadOnlyList<ChangeRow>> BeforeAsync(SqliteConnection c, IReadOnlyCollection<string> entities,
        IReadOnlyCollection<long>? projectIds,
        long? beforeSeq, int limit, CancellationToken ct, string? agent = null, bool notAgent = false,
        (string Entity, IReadOnlyCollection<long> Ids)? also = null)
    {
        var cmd = Command(c, BeforeSql);
        cmd.Parameters.AddWithValue("$entities", JsonSerializer.Serialize(entities));
        cmd.Parameters.AddWithValue("$projects",
            projectIds is null ? DBNull.Value : JsonSerializer.Serialize(projectIds));
        cmd.Parameters.AddWithValue("$alsoEntity", also is { } a ? a.Entity : DBNull.Value);
        cmd.Parameters.AddWithValue("$alsoIds", JsonSerializer.Serialize(also?.Ids ?? []));
        cmd.Parameters.AddWithValue("$before", beforeSeq is { } before ? before : DBNull.Value);
        cmd.Parameters.AddWithValue("$agent", (object?)agent ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$not", notAgent ? 1 : 0);
        cmd.Parameters.AddWithValue("$limit", limit);
        return ReadAsync(cmd, ct);
    }

    /// <summary>
    ///     Rows of the given entity sets, newest first, before <paramref name="beforeSeq" />, at most
    ///     <paramref name="limit" />. Filters: the row's agent is <paramref name="agent" /> (with <paramref name="notAgent" />:
    ///     anyone else, no agent included); its <c>Changed</c> lists <paramref name="changedField" /> (camelCase; a create row
    ///     lists nothing). One statement per set over the <c>(Entity, EntityId, Seq)</c> index, merged.
    /// </summary>
    public static async Task<IReadOnlyList<ChangeRow>> RowsForAsync(SqliteConnection c,
        IReadOnlyList<(string Entity, IReadOnlyCollection<long> Ids)> sets,
        long? beforeSeq, int limit, CancellationToken ct, string? agent = null, bool notAgent = false,
        string? changedField = null)
    {
        ArgumentNullException.ThrowIfNull(sets);
        var rows = new List<ChangeRow>();
        foreach (var (entity, ids) in sets)
        {
            if (ids.Count == 0)
                continue;
            var cmd = RowsForParameters(Command(c, RowsForSql), entity, ids, agent, notAgent, changedField);
            cmd.Parameters.AddWithValue("$before", beforeSeq is { } before ? before : DBNull.Value);
            cmd.Parameters.AddWithValue("$limit", limit);
            rows.AddRange(await ReadAsync(cmd, ct).ConfigureAwait(false));
        }

        return [.. rows.OrderByDescending(r => r.Seq).Take(limit)];
    }

    /// <summary>How many rows <see cref="RowsForAsync" /> matches with no position and no limit.</summary>
    public static async Task<int> CountForAsync(SqliteConnection c,
        IReadOnlyList<(string Entity, IReadOnlyCollection<long> Ids)> sets,
        CancellationToken ct, string? agent = null, bool notAgent = false, string? changedField = null)
    {
        ArgumentNullException.ThrowIfNull(sets);
        var total = 0L;
        foreach (var (entity, ids) in sets)
        {
            if (ids.Count == 0)
                continue;
            using var cmd = RowsForParameters(Command(c, CountForSql), entity, ids, agent, notAgent, changedField);
            total += (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }

        return checked((int)total);
    }

    private static SqliteCommand RowsForParameters(SqliteCommand cmd, string entity, IReadOnlyCollection<long> ids,
        string? agent, bool notAgent,
        string? changedField)
    {
        cmd.Parameters.AddWithValue("$entity", entity);
        cmd.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids));
        cmd.Parameters.AddWithValue("$agent", (object?)agent ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$not", notAgent ? 1 : 0);
        cmd.Parameters.AddWithValue("$field", (object?)changedField ?? DBNull.Value);
        return cmd;
    }

    private static async Task<IReadOnlyList<long>> IdsAsync(SqliteCommand cmd, CancellationToken ct)
    {
        using (cmd)
        {
            using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            var ids = new List<long>();
            while (await r.ReadAsync(ct).ConfigureAwait(false))
                ids.Add(r.GetInt64(0));
            return ids;
        }
    }

    /// <summary>Rebuilds an entity from a row's <c>After</c>, converting stored values back through the model's converters.</summary>
    public static T Materialize<T>(IModel model, string after) where T : class, new()
    {
        var type = model.FindEntityType(typeof(T)) ??
                   throw new InvalidOperationException($"{typeof(T).Name} is not in the model");
        using var json = JsonDocument.Parse(after);
        var entity = new T();
        foreach (var p in type.GetProperties())
        {
            if (p.PropertyInfo is null || !json.RootElement.TryGetProperty(
                                           JsonNamingPolicy.CamelCase.ConvertName(p.Name), out var value)
                                       || value.ValueKind == JsonValueKind.Null)
                continue;
            p.PropertyInfo.SetValue(entity, ModelValue(p, value));
        }

        return entity;
    }

    /// <summary>A logged column value back in the property's model form; null stays null.</summary>
    public static object? ModelValue(IProperty p, JsonElement value)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        var converter = p.GetTypeMapping().Converter;
        var stored = value.Deserialize(converter?.ProviderClrType ?? p.ClrType);
        return converter is null ? stored : converter.ConvertFromProvider(stored);
    }

    private static SqliteCommand Command(SqliteConnection c, string sql)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd;
    }

    private static async Task<IReadOnlyList<ChangeRow>> ReadAsync(SqliteCommand cmd, CancellationToken ct)
    {
        using (cmd)
        {
            using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            var rows = new List<ChangeRow>();
            while (await r.ReadAsync(ct).ConfigureAwait(false))
                rows.Add(new ChangeRow(r.GetInt64(0), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)),
                    r.GetString(2), r.GetInt64(3),
                    r.GetString(4), r.GetString(5), Text(r, 6), Text(r, 7), Text(r, 8), Text(r, 9), Text(r, 10),
                    Number(r, 11), Number(r, 12), Number(r, 13), Number(r, 14)));
            return rows;
        }
    }

    private static string? Text(SqliteDataReader r, int i)
    {
        return r.IsDBNull(i) ? null : r.GetString(i);
    }

    private static long? Number(SqliteDataReader r, int i)
    {
        return r.IsDBNull(i) ? null : r.GetInt64(i);
    }
}