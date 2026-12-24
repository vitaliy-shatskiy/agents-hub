using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Memory;

/// <summary>Fact changes for the capsule's <c>changed</c> section (D82, D95).</summary>
public sealed partial class MemoryService
{
    internal const string SupersededReason = "superseded";

    /// <summary>Change rows read per capsule; more than that left unread is said (<see cref="FactChangePage.More" />).</summary>
    private const int ChangeScan = 1000;

    /// <summary>
    ///     The stale reason as the capsule shows it: at most this many characters (a check's reason can carry an
    ///     exception message).
    /// </summary>
    private const int ReasonLength = 80;

    /// <summary>What a stale row says; its reason travels apart (<see cref="FactChange.StaleReason" />).</summary>
    private const string StaleWhat = "fact stale";

    private static readonly string IsStaleField = Field(nameof(Fact.IsStale));
    private static readonly string StaleReasonField = Field(nameof(Fact.StaleReason));
    private static readonly string ValidToField = Field(nameof(Fact.ValidTo));
    private static readonly string SupersedesField = Field(nameof(Fact.SupersedesId));

    /// <summary>Fields a verification or a stale clear touches: such a row changes nothing an agent should re-read.</summary>
    private static readonly HashSet<string> VerifyFields = new(StringComparer.Ordinal)
    {
        IsStaleField, StaleReasonField, Field(nameof(Fact.StaleAt)), Field(nameof(Fact.VerifiedAt)),
        Field(nameof(Fact.UpdatedAt))
    };

    /// <summary>Rows that only verify a fact that is not stale are left out in SQL, so hourly checks do not use up the scan.</summary>
    internal static readonly string ChangeSql = $"""
                                                 SELECT c.Seq, c.At, c.EntityId, c.Op, c.After, c.Changed, c.Session, c.Agent, f.IsStale,
                                                        EXISTS (SELECT 1 FROM mem_Fact s WHERE s.SupersedesId = f.Id),
                                                        EXISTS (SELECT 1 FROM mem_Fact s WHERE s.SupersedesId = f.Id AND {Visible("s")}),
                                                        EXISTS (SELECT 1 FROM mem_Fact p WHERE p.Id = f.SupersedesId AND {Visible("p")})
                                                 FROM log_Change c JOIN mem_Fact f ON f.Id = c.EntityId
                                                 WHERE c.Entity = $entity AND c.Op <> '{LogSchemaSync.Op}' AND c.Seq > $after AND c.Seq <= $upTo AND {Visible("f")}
                                                   AND NOT (c.Op = 'update' AND f.IsStale = 0
                                                            AND NOT EXISTS (SELECT 1 FROM json_each(c.Changed) j
                                                                            WHERE json_extract(j.value, '$.f') NOT IN ({string.Join(", ", VerifyFields.Order(StringComparer.Ordinal).Select(x => $"'{x}'"))})))
                                                 ORDER BY c.Seq DESC
                                                 LIMIT $scan
                                                 """;

    internal static readonly string NewestChangeSql = $"""
                                                       SELECT c.Seq FROM log_Change c JOIN mem_Fact f ON f.Id = c.EntityId
                                                       WHERE c.Entity = $entity AND c.Seq > $after AND {Visible("f")}
                                                       ORDER BY c.Seq DESC
                                                       LIMIT 1
                                                       """;

    public async Task<IReadOnlyList<FactChange>> ChangesForProjectAsync(long projectId, long afterSeq, int limit,
        CancellationToken ct)
    {
        return (await ChangesPageForProjectAsync(projectId, afterSeq, long.MaxValue, limit, ct).ConfigureAwait(false))
            .Changes;
    }

    /// <summary>The latest change of each fact the project sees in the range, newest first (D82).</summary>
    /// <remarks>
    /// A stale row's raw reason is returned apart, to be redacted per scope. A superseded fact shows through its successor when visible.
    /// A newest row that says nothing gives way to an older one; an archived fact imported already closed is never shown.
    /// </remarks>
    public async Task<FactChangePage> ChangesPageForProjectAsync(long projectId, long afterSeq, long upToSeq, int limit,
        CancellationToken ct)
    {
        if (limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxLimit}");
        var scope = await ScopeAsync(OrgScope.Project(projectId), ct).ConfigureAwait(false);
        return await ReadAsync(async (db, c) =>
        {
            using var cmd = Command(Connection(db), ChangeSql, scope);
            cmd.Parameters.AddWithValue("$after", afterSeq);
            cmd.Parameters.AddWithValue("$upTo", upToSeq);
            cmd.Parameters.AddWithValue("$scan", ChangeScan);
            using var r = await cmd.ExecuteReaderAsync(c).ConfigureAwait(false);
            var (changes, rows) = await ReadChangeRowsAsync(r, limit, c).ConfigureAwait(false);

            // a full page, or a scan that stopped at its limit before the mark: older changes may be left out
            var more = changes.Count > limit || rows == ChangeScan;
            return new FactChangePage([.. changes.Take(limit)], more);
        }, ct).ConfigureAwait(false);
    }

    public async Task<long> NewestFactSeqAsync(long projectId, long afterSeq, CancellationToken ct)
    {
        var scope = await ScopeAsync(OrgScope.Project(projectId), ct).ConfigureAwait(false);
        return await ReadAsync(async (db, c) =>
        {
            using var cmd = Command(Connection(db), NewestChangeSql, scope);
            cmd.Parameters.AddWithValue("$after", afterSeq);
            return await cmd.ExecuteScalarAsync(c).ConfigureAwait(false) is long seq ? seq : 0;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>SQL predicate: the project sees fact <paramref name="a"/>, retired or not, by the same rule as <c>InScope</c>.</summary>
    /// <remarks><paramref name="a"/> and the merged-into alias <c>m</c> must not be reused as inner aliases (<c>cf</c>, <c>v</c>, <c>d</c>, <c>k</c>).</remarks>
    private static string Visible(string a, bool followMerge = true)
    {
        return $"""
                ({a}.ProjectId = $projectId OR ({a}.ProjectId IS NULL AND (
                    ({a}.OrgId = $projectOrg AND {a}.MergedIntoId IS NULL
                     AND NOT EXISTS (SELECT 1 FROM mem_CardFact cf WHERE cf.FactId = {a}.Id AND (cf.IsRemoved = 0 OR {a}.ValidTo IS NOT NULL)))
                    OR EXISTS (SELECT 1 FROM mem_CardFact cf
                               JOIN mem_CardVisibility v ON v.CardId = cf.CardId AND v.IsRemoved = 0
                               JOIN mem_Directory d ON d.Id = v.DirectoryId
                               WHERE cf.FactId = {a}.Id AND (cf.IsRemoved = 0 OR {a}.ValidTo IS NOT NULL)
                                 AND (d.ProjectId = $projectId OR (d.ProjectId IS NULL AND d.OrgId = $projectOrg)))))
                 OR ($workProject = 1 AND {a}.OrgId IN (SELECT value FROM json_each($personal))
                     AND EXISTS (SELECT 1 FROM mem_CardFact cf JOIN mem_Card k ON k.Id = cf.CardId
                                 WHERE cf.FactId = {a}.Id AND (cf.IsRemoved = 0 OR {a}.ValidTo IS NOT NULL) AND k.Type IN ('User', 'Feedback')
                                   AND k.OrgId IN (SELECT value FROM json_each($personal))))
                 {(followMerge ? $"OR ({a}.MergedIntoId IS NOT NULL AND EXISTS (SELECT 1 FROM mem_Fact m WHERE m.Id = {a}.MergedIntoId AND {Visible("m", false)}))" : "")})
                """;
    }

    private static string Field(string property)
    {
        return JsonNamingPolicy.CamelCase.ConvertName(property);
    }


    // CA2100: the SQL is ChangeSql or NewestChangeSql, both built from constants at type load
    [SuppressMessage("Security", "CA2100", Justification = "only the two SQL texts built from constants")]
    private static SqliteCommand Command(SqliteConnection connection, string sql, BoundScope scope)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$entity", FactEntity);
        // the same scope parameters the project's other reads bind
        cmd.Parameters.AddRange(scope.Parameters());
        return cmd;
    }

    /// <summary>What a change row says (null: nothing), a stale reason apart, and whether older rows of the fact are superseded by it.</summary>
    private static (string? What, string? StaleReason, bool Done) FactWhat(ChangeFacts row)
    {
        if (ReadChange(row) is not { } parsed)
            return (null, null, false); // a damaged row is no reason to fail a session start
        var (what, done) = SaidWhat(parsed.After, parsed.Changed, row);
        return (what, string.Equals(what, StaleWhat, StringComparison.Ordinal) ? RawReason(parsed.After) : null, done);
    }

    private static (string? What, bool Done) SaidWhat(JsonElement a, HashSet<string> changed, ChangeFacts row)
    {
        var closed = a.TryGetProperty(ValidToField, out var to) && to.ValueKind != JsonValueKind.Null;
        if (string.Equals(row.Op, "create", StringComparison.Ordinal))
            return CreatedWhat(a, closed, row);
        if (changed.Contains(ValidToField) && closed)
            return row.HasSuccessor && row.SuccessorSeen ? (null, true) : ("fact retired", true);
        if (closed)
            return (null, false); // a reason set on a closed fact: its retirement row says it
        return EditedWhat(a, changed, row);
    }

    private static (JsonElement After, HashSet<string> Changed)? ReadChange(ChangeFacts row)
    {
        try
        {
            using var after = JsonDocument.Parse(row.After);
            var changed = new HashSet<string>(StringComparer.Ordinal);
            if (row.Changed is not null)
            {
                using var doc = JsonDocument.Parse(row.Changed);
                foreach (var f in doc.RootElement.EnumerateArray())
                    if (f.TryGetProperty("f", out var name) && name.GetString() is { } n)
                        changed.Add(n);
            }
            return (after.RootElement.Clone(), changed);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static (string? What, bool Done) CreatedWhat(JsonElement a, bool closed, ChangeFacts row)
    {
        if (closed)
            return (null, true); // an archived fact the import wrote closed: never live
        var edit = a.TryGetProperty(SupersedesField, out var sup) && sup.ValueKind == JsonValueKind.Number &&
                   row.PredecessorSeen;
        return (edit ? "fact edited" : "new fact", true);
    }

    /// <summary>The page's change rows and how many rows were scanned; an older row of a fact already shown is skipped.</summary>
    private static async Task<(List<FactChange> Changes, int Rows)> ReadChangeRowsAsync(SqliteDataReader r, int limit,
        CancellationToken c)
    {
        var shown = new HashSet<long>();
        var changes = new List<FactChange>();
        var rows = 0;
        while (changes.Count <= limit && await r.ReadAsync(c).ConfigureAwait(false))
        {
            rows++;
            var id = r.GetInt64(2);
            if (shown.Contains(id))
                continue; // an older row of a fact already shown
            var (what, reason, done) = FactWhat(await ReadChangeFactsAsync(r, c).ConfigureAwait(false));
            if (done)
                shown.Add(id);
            if (what is null)
                continue;
            changes.Add(await ToChangeAsync(r, id, what, reason, c).ConfigureAwait(false));
        }
        return (changes, rows);
    }

    private static async Task<ChangeFacts> ReadChangeFactsAsync(SqliteDataReader r, CancellationToken c)
    {
        return new ChangeFacts(r.GetString(3), r.GetString(4),
            await r.IsDBNullAsync(5, c).ConfigureAwait(false) ? null : r.GetString(5),
            r.GetInt64(8) != 0, r.GetInt64(9) != 0, r.GetInt64(10) != 0, r.GetInt64(11) != 0);
    }

    private static async Task<FactChange> ToChangeAsync(SqliteDataReader r, long id, string what, string? reason,
        CancellationToken c)
    {
        var session = await r.IsDBNullAsync(6, c).ConfigureAwait(false) ? null : r.GetString(6);
        var agent = await r.IsDBNullAsync(7, c).ConfigureAwait(false) ? null : r.GetString(7);
        return new FactChange(r.GetInt64(0), new FactRef(id).ToString(), what,
            session is null ? agent : "s:" + session[..Math.Min(8, session.Length)],
            DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)), reason);
    }

    private static (string? What, bool Done) EditedWhat(JsonElement a, HashSet<string> changed, ChangeFacts row)
    {
        var stale = a.TryGetProperty(IsStaleField, out var st) && (st.ValueKind == JsonValueKind.True ||
                                                                   (st.ValueKind == JsonValueKind.Number &&
                                                                    st.GetInt64() != 0));
        if (stale && (changed.Contains(IsStaleField) || changed.Contains(StaleReasonField)))
            return row.StaleNow
                ? (StaleWhat, true)
                : (null, false); // verified since: an older row may still say something
        if (changed.Count == 0 || changed.IsSubsetOf(VerifyFields))
            return (null, false);
        return ("fact edited", true);
    }

    private static string? RawReason(JsonElement after)
    {
        return after.TryGetProperty(StaleReasonField, out var reason) && reason.ValueKind == JsonValueKind.String &&
               !string.IsNullOrWhiteSpace(reason.GetString())
            ? reason.GetString()!.Trim() // non-null: a string value that is not blank
            : null;
    }

    /// <summary>The reason as a change line says it, cut short; a caller showing another scope's reason redacts it first (the cut may split a path).</summary>
    public static string ReasonSuffix(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return "";
        var text = reason.Trim().Replace("\n", "; ", StringComparison.Ordinal); // one reason per line (FactFreshness)
        return ": " + (text.Length <= ReasonLength ? text : string.Concat(text.AsSpan(0, ReasonLength - 1), "…"));
    }

    /// <summary>A change row and what the capsule needs beside it.</summary>
    private sealed record ChangeFacts(
        string Op,
        string After,
        string? Changed,
        bool StaleNow,
        bool HasSuccessor,
        bool SuccessorSeen,
        bool PredecessorSeen);
}