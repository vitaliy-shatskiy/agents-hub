using System.Reflection;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace AgentsHub.Storage;

/// <summary>
///     Keeps the change log explaining the tables across a schema change, which alters rows without a save. After the
///     migrations, each logged row whose last <c>After</c> differs from it only in shape (added or dropped columns, shared
///     fields equal) gets one <see cref="Op" /> row. A differing shared field, or an added field holding neither its newest
///     logged value nor the column's plain default, is a write the log missed: left for <see cref="LogVerifier" />.
/// </summary>
public static class LogSchemaSync
{
    /// <summary>The <c>Op</c> of a row this class writes: no write changed the entity, a migration changed its columns.</summary>
    public const string Op = "schema";

    private static readonly MethodInfo GetFieldValue =
        typeof(SqliteDataReader).GetMethod(nameof(SqliteDataReader.GetFieldValue), [typeof(int)])!;

    /// <summary>Appends the <see cref="Op" /> rows for every logged entity of <paramref name="model" />, in one transaction.</summary>
    /// <returns>The number of rows appended.</returns>
    public static async Task<int> AppendAsync(SqliteConnection c, IModel model, TimeProvider time, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(time);
        using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        var appended = 0;
        foreach (var type in model.GetEntityTypes())
            if (type.ClrType.GetCustomAttribute<LogEntityAttribute>() is { } log && type.GetTableName() is { } table)
                appended += await AppendAsync(c, log.Name, type, table, time.GetUtcNow().ToUnixTimeMilliseconds(), ct)
                    .ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return appended;
    }

    private static async Task<int> AppendAsync(SqliteConnection c, string entity, IEntityType type, string table,
        long at, CancellationToken ct)
    {
        var last = await LastAsync(c, entity, ct).ConfigureAwait(false);
        if (last.Count == 0)
            return 0;
        var properties = type.GetProperties().ToList();
        var known = await LogVerifier.KnownTableAsync(c, table, ct).ConfigureAwait(false);
        var rows = new List<(long Id, Reshape Change, Last Last)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = LogVerifier.SelectAllSql(known);
            using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < r.FieldCount; i++)
                ordinals.Add(r.GetName(i), i);
            // The model and the table disagree: nothing to append.
            if (ordinals.Count != properties.Count || properties.Any(p => !ordinals.ContainsKey(p.GetColumnName())))
                return 0;
            var idColumn = r.GetOrdinal(nameof(ILogged.Id));
            while (await r.ReadAsync(ct).ConfigureAwait(false))
                if (last.TryGetValue(r.GetInt64(idColumn), out var logged) &&
                    Reshaped(logged.After, r, properties, ordinals) is { } change)
                    rows.Add((r.GetInt64(idColumn), change, logged));
        }

        var defaults = await LogVerifier.ColumnDefaultsAsync(c, known, ct).ConfigureAwait(false);
        var logRows = new List<(long Id, string After, string Changed, Last Last)>();
        foreach (var (id, change, logged) in rows)
            if (await HoldsWhatTheLogLastSaidAsync(c, entity, id, change.Missing, defaults, ct).ConfigureAwait(false))
                logRows.Add((id, change.After, change.Changed, logged));
        using var insert = c.CreateCommand();
        insert.CommandText = """
                             INSERT INTO log_Change (At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId)
                             VALUES ($at, $entity, $entityId, $op, $after, $changed, NULL, NULL, NULL, $agent, NULL, $orgId, $projectId)
                             """;
        foreach (var (id, after, changed, logged) in logRows)
        {
            insert.Parameters.Clear();
            insert.Parameters.AddWithValue("$at", at);
            insert.Parameters.AddWithValue("$entity", entity);
            insert.Parameters.AddWithValue("$entityId", id);
            insert.Parameters.AddWithValue("$op", Op);
            insert.Parameters.AddWithValue("$after", after);
            insert.Parameters.AddWithValue("$changed", changed);
            insert.Parameters.AddWithValue("$agent", ChangeContext.Hub.Agent);
            // A schema change moves no row between orgs or projects.
            insert.Parameters.AddWithValue("$orgId", logged.OrgId);
            insert.Parameters.AddWithValue("$projectId", logged.ProjectId);
            await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return logRows.Count;
    }

    /// <summary>
    ///     False when a field the last log row lacks holds neither its newest logged value nor the column's plain default: a
    ///     write the log missed, which a schema row would wrongly explain. A field with neither to compare (a dropped or
    ///     expression default) is taken as stored.
    /// </summary>
    private static async Task<bool> HoldsWhatTheLogLastSaidAsync(SqliteConnection c, string entity, long id,
        List<Missing> missing,
        Dictionary<string, string?> defaults, CancellationToken ct)
    {
        foreach (var m in missing)
        {
            var (ok, expected) = await LogVerifier
                .CheckAbsentAsync(c, entity, id, m.Field, defaults[m.Column], m.Stored, ct).ConfigureAwait(false);
            if (expected is not null && !ok)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     The row's new <c>After</c> and <c>Changed</c> when its last <c>After</c> differs only in shape; null when they agree
    ///     or a shared field differs.
    /// </summary>
    private static Reshape? Reshaped(string lastAfter, SqliteDataReader r, List<IProperty> properties,
        Dictionary<string, int> ordinals)
    {
        using var doc = JsonDocument.Parse(lastAfter);
        var logged = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
        var added = new List<string>();
        var missing = new List<Missing>();
        foreach (var (column, i) in ordinals)
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(column);
            if (!logged.Remove(name, out var value))
            {
                added.Add(name);
                missing.Add(new Missing(column, name, r.GetValue(i)));
            }
            else if (!LogVerifier.AreEqual(value, r.GetValue(i)))
            {
                return null; // a write the log missed: the verifier reports it
            }
        }

        if (added.Count == 0 && logged.Count == 0)
            return null;
        // The interceptor's shape: every property in model order, camelCase, values as their columns store them.
        var after = properties.ToDictionary(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name),
            p => Stored(r, ordinals[p.GetColumnName()], p));
        var changed = added.Select(f => new ChangeLogInterceptor.FieldChange(f, null))
            .Concat(logged.Select(f => new ChangeLogInterceptor.FieldChange(f.Key, f.Value.Clone())));
        return new Reshape(JsonSerializer.Serialize(after, ChangeLogInterceptor.Json),
            JsonSerializer.Serialize(changed, ChangeLogInterceptor.Json), missing);
    }

    /// <summary>The stored value as the provider type EF reads it (a bool, not its INTEGER), as the interceptor logs it.</summary>
    private static object? Stored(SqliteDataReader r, int ordinal, IProperty p)
    {
        if (r.IsDBNull(ordinal))
            return null;
        var type = p.GetTypeMapping().Converter?.ProviderClrType ?? p.ClrType;
        type = Nullable.GetUnderlyingType(type) ?? type;
        return GetFieldValue.MakeGenericMethod(type).Invoke(r, [ordinal]);
    }

    /// <summary>The last log row of every id of the entity.</summary>
    private static async Task<Dictionary<long, Last>> LastAsync(SqliteConnection c, string entity, CancellationToken ct)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
                          SELECT EntityId, After, OrgId, ProjectId FROM log_Change
                          WHERE Seq IN (SELECT max(Seq) FROM log_Change WHERE Entity = $entity GROUP BY EntityId)
                          """;
        cmd.Parameters.AddWithValue("$entity", entity);
        using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var last = new Dictionary<long, Last>();
        while (await r.ReadAsync(ct).ConfigureAwait(false))
            last.Add(r.GetInt64(0), new Last(r.GetString(1), r.GetValue(2), r.GetValue(3)));
        return last;
    }

    private sealed record Last(string After, object OrgId, object ProjectId);

    /// <summary>A field the row's last <c>After</c> lacks, with the column it is and the value the column holds.</summary>
    private sealed record Missing(string Column, string Field, object Stored);

    private sealed record Reshape(string After, string Changed, List<Missing> Missing);
}