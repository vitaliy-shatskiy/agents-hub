using System.Text.Json;
using AgentsHub.Storage;

namespace AgentsHub.Memory;

public sealed partial class MemoryService
{
    /// <summary>Change rows per scan step: the most ids one visibility read takes.</summary>
    private const int ActivityChunk = MaxLimit;

    /// <summary>Scan steps one page makes at most before it says there may be more.</summary>
    private const int ActivityReads = 20;

    private static readonly string RetireReasonField = Field(nameof(Domain.Fact.RetireReason));

    public async Task<FactChangePage> FactActivityAsync(OrgScope scope, long? beforeSeq, int limit,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxLimit}");
        var items = new List<FactChange>();
        var before = beforeSeq;
        var exhausted = false;
        for (var read = 0; read < ActivityReads && items.Count <= limit && !exhausted; read++)
        {
            var from = before;
            var rows = await ReadAsync(
                (db, c) => ChangeLogReader.BeforeAsync(Connection(db), [FactEntity], null, from, ActivityChunk, c),
                ct).ConfigureAwait(false);
            items.AddRange(await SeenChangesAsync(rows, scope, ct).ConfigureAwait(false));
            exhausted = rows.Count < ActivityChunk;
            before = rows.Count > 0 ? rows[^1].Seq : before;
        }

        return new FactChangePage([.. items.Take(limit)], items.Count > limit || !exhausted, before);
    }

    /// <summary>The visibility rule applies before anything is said about a row.</summary>
    private async Task<IReadOnlyList<FactChange>> SeenChangesAsync(IReadOnlyList<ChangeRow> rows, OrgScope scope,
        CancellationToken ct)
    {
        if (rows.Count == 0)
            return [];
        var seen = (await VisibleFactsAsync([.. rows.Select(r => r.EntityId).Distinct()], scope, ct)
            .ConfigureAwait(false)).ToHashSet();
        var changes = new List<FactChange>();
        foreach (var row in rows.Where(r => seen.Contains(r.EntityId)))
            if (ActivityWhat(row) is { } said)
                changes.Add(new FactChange(row.Seq, new FactRef(row.EntityId).ToString(), said.What,
                    row.Session is { } s ? "s:" + s[..Math.Min(8, s.Length)] : row.Agent, row.At, said.StaleReason));
        return changes;
    }

    /// <summary>The feed's wording of one fact row (null: nothing); a stale reason is returned apart so the site can redact it.</summary>
    private static (string What, string? StaleReason)? ActivityWhat(ChangeRow row)
    {
        if (string.Equals(row.Op, LogSchemaSync.Op, StringComparison.Ordinal))
            return null;
        JsonElement a;
        HashSet<string> changed;
        try
        {
            using var after = JsonDocument.Parse(row.After);
            a = after.RootElement.Clone();
            changed = ChangedFields(row.Changed);
        }
        catch (JsonException)
        {
            return null; // a damaged row is no reason to fail the feed
        }

        var closed = a.TryGetProperty(ValidToField, out var to) && to.ValueKind != JsonValueKind.Null;
        if (string.Equals(row.Op, "create", StringComparison.Ordinal))
            return closed ? null : (CreatedWhat(a), null);
        if (changed.Contains(ValidToField) && closed)
            return (ClosedWhat(a), null);
        // a reason added to an already stale fact is still a stale row, never a verification
        if (IsTrue(a, IsStaleField) && (changed.Contains(IsStaleField) || changed.Contains(StaleReasonField)))
            return (StaleWhat, RawReason(a));
        return (changed.Count > 0 && changed.IsSubsetOf(VerifyFields) ? "fact verified" : "fact edited", null);
    }

    private static string CreatedWhat(JsonElement after)
    {
        return after.TryGetProperty(SupersedesField, out var sup) && sup.ValueKind == JsonValueKind.Number
            ? "fact edited: a new wording of " + new FactRef(sup.GetInt64())
            : "new fact";
    }

    private static string ClosedWhat(JsonElement after)
    {
        return after.TryGetProperty(RetireReasonField, out var why) && why.ValueKind == JsonValueKind.String &&
               string.Equals(why.GetString(), SupersededReason, StringComparison.Ordinal)
            ? "fact superseded"
            : "fact retired";
    }

    private static bool IsTrue(JsonElement row, string name)
    {
        return row.TryGetProperty(name, out var v) &&
               (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.Number && v.GetInt64() != 0));
    }

    private static HashSet<string> ChangedFields(string? changedJson)
    {
        var changed = new HashSet<string>(StringComparer.Ordinal);
        if (changedJson is null)
            return changed;
        using var doc = JsonDocument.Parse(changedJson);
        foreach (var f in doc.RootElement.EnumerateArray())
            if (f.TryGetProperty("f", out var name) && name.GetString() is { } n)
                changed.Add(n);
        return changed;
    }
}
