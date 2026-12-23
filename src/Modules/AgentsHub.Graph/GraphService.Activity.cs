using System.Text.Json;
using AgentsHub.Graph.Persistence;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

/// <summary>
/// The activity feed of hand-made edges. Parser edges are no activity: an index run rewrites thousands.
/// </summary>
public sealed partial class GraphService
{
    public const int MaxHandEdgeActivity = 100;

    private const int ActivityChunk = 200, ActivityReads = 20;

    /// <summary>Newest first; a row shows only when both its ends exist and are admitted (null admits all).</summary>
    public async Task<HandEdgeActivityPage> HandEdgeActivityAsync(IReadOnlyCollection<long> orgs, AdmitNodes? admit,
        long? beforeSeq, int limit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        if (limit is < 1 or > MaxHandEdgeActivity)
            throw new RefusedException($"limit {limit} is outside 1..{MaxHandEdgeActivity}");
        var visible = orgs.Distinct().ToList();
        var items = new List<HandEdgeActivity>();
        var before = beforeSeq;
        var exhausted = false;
        for (var read = 0; read < ActivityReads && items.Count <= limit && !exhausted; read++)
        {
            var from = before;
            var (rows, nodes) = await ReadAsync((db, c) => HandEdgeStepAsync(db, visible, from, c), ct)
                .ConfigureAwait(false);
            items.AddRange(await AdmittedAsync(rows, nodes, admit, ct).ConfigureAwait(false));
            exhausted = rows.Count < ActivityChunk;
            before = rows.Count > 0 ? rows[^1].Seq : before;
        }

        return new HandEdgeActivityPage([.. items.Take(limit)], items.Count > limit || !exhausted, before);
    }

    private static async Task<(List<HandEdgeRow> Rows, Dictionary<long, NodeView> Nodes)> HandEdgeStepAsync(
        GraphDbContext db, List<long> orgs, long? before, CancellationToken ct)
    {
        var rows = await HandEdgeRowsAsync((SqliteConnection)db.Database.GetDbConnection(), orgs, before, ct)
            .ConfigureAwait(false);
        var ids = rows.SelectMany(x => new[] { x.FromId, x.ToId }).Distinct().ToList();
        var nodes = await db.Nodes.AsNoTracking().Where(x => ids.Contains(x.Id) && orgs.Contains(x.OrgId))
            .ToListAsync(ct).ConfigureAwait(false);
        return (rows, nodes.Select(View).ToDictionary(v => v.Id));
    }

    private static async Task<IReadOnlyList<HandEdgeActivity>> AdmittedAsync(List<HandEdgeRow> rows,
        Dictionary<long, NodeView> nodes, AdmitNodes? admit, CancellationToken ct)
    {
        var admitted = admit is null || nodes.Count == 0
            ? nodes.Keys.ToHashSet()
            : await admit([.. nodes.Values], ct).ConfigureAwait(false);
        return
        [
            .. rows.Where(r => admitted.Contains(r.FromId) && admitted.Contains(r.ToId) &&
                               nodes.ContainsKey(r.FromId) && nodes.ContainsKey(r.ToId))
                .Select(r => new HandEdgeActivity(r.Seq, r.Removed ? "edge removed by hand" : "edge added by hand",
                    nodes[r.FromId].Ref, r.Kind, nodes[r.ToId].Ref, r.By, r.At))
        ];
    }

    // create and removal rows only: a schema sync or a confidence or fingerprint update is no activity
    private static async Task<List<HandEdgeRow>> HandEdgeRowsAsync(SqliteConnection connection, List<long> orgs,
        long? before, CancellationToken ct)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
                          SELECT c.Seq, c.At, c.Op, c.After, c.Session, c.Agent FROM log_Change c
                          WHERE c.Entity = $entity AND ($before IS NULL OR c.Seq < $before)
                            AND json_extract(c.After, '$.origin') = $origin
                            AND json_extract(c.After, '$.orgId') IN (SELECT value FROM json_each($orgs))
                            AND (c.Op = 'create' OR (c.Op = 'update' AND EXISTS (SELECT 1 FROM json_each(c.Changed) j
                                                                               WHERE json_extract(j.value, '$.f') = 'isRemoved')))
                          ORDER BY c.Seq DESC
                          LIMIT $limit
                          """;
        cmd.Parameters.AddWithValue("$entity", EdgeEntity);
        cmd.Parameters.AddWithValue("$before", before is { } b ? b : DBNull.Value);
        cmd.Parameters.AddWithValue("$origin", AgentOrigin);
        cmd.Parameters.AddWithValue("$orgs", JsonSerializer.Serialize(orgs));
        cmd.Parameters.AddWithValue("$limit", ActivityChunk);
        var rows = new List<HandEdgeRow>();
        using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            using var after = JsonDocument.Parse(r.GetString(3));
            var e = after.RootElement;
            var session = await r.IsDBNullAsync(4, ct).ConfigureAwait(false) ? null : r.GetString(4);
            var agent = await r.IsDBNullAsync(5, ct).ConfigureAwait(false) ? null : r.GetString(5);
            rows.Add(new HandEdgeRow(r.GetInt64(0), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)),
                e.GetProperty("fromId").GetInt64(), e.GetProperty("toId").GetInt64(),
                e.GetProperty("kind").GetString() ?? "",
                string.Equals(r.GetString(2), "update", StringComparison.Ordinal) && IsTrue(e, "isRemoved"),
                session is null ? agent : "s:" + session[..Math.Min(8, session.Length)]));
        }

        return rows;
    }

    private static bool IsTrue(JsonElement row, string name)
    {
        return row.TryGetProperty(name, out var v) &&
               (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.Number && v.GetInt64() != 0));
    }

    private sealed record HandEdgeRow(
        long Seq,
        DateTimeOffset At,
        long FromId,
        long ToId,
        string Kind,
        bool Removed,
        string? By);
}
