using AgentsHub.Formats;
using AgentsHub.Memory.Persistence;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Push;

/// <summary>The fact pack: a brief's facts in one table with its own budget.</summary>
public sealed partial class FactPushService
{
    /// <summary>Named facts first, then linked, then found; scoped as a push, never one already sent, cut as a push cuts rows.</summary>
    public async Task<PackResult> PackAsync(PackQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var chars = query.BudgetChars <= 0 ? PackChars : Math.Min(query.BudgetChars, MaxPackChars);
        var project = string.IsNullOrWhiteSpace(query.ProjectDirectory)
            ? null
            : await ubt.ProjectForPathAsync(query.ProjectDirectory, ct).ConfigureAwait(false);
        var (classOf, allowed) = await PackScopeAsync(query.Class, project is null, ct).ConfigureAwait(false);
        var (epoch, already) = await PackSentAsync(query.SessionKey, ct).ConfigureAwait(false);
        var (order, anchors) = await PackOrderAsync(query, project?.Id, already, ct).ConfigureAwait(false);
        var candidates = await CandidatesAsync(order, allowed, MaxPackFacts, id => anchors[id], ct)
            .ConfigureAwait(false);

        var f = PackRows(candidates, classOf, chars);
        var text = PackText(f);
        while (f.Chosen.Count > 0 && text.Length > chars)
        {
            var last = f.Chosen[^1].Fact.DisplayId;
            f.Rows.RemoveAt(f.Rows.Count - 1);
            f.Chosen.RemoveAt(f.Chosen.Count - 1);
            f.Cut.Remove(last);
            f.Left.Insert(0, last);
            text = PackText(f);
        }

        var facts = f.Chosen
            .Select(x => new PackedFact(x.Fact.Id, x.Fact.DisplayId, classOf[x.Fact.OrgId], x.Anchor)).ToList();
        var pushId = query.SessionKey is { } session && f.Chosen.Count > 0
            ? Hold(session, 0, epoch,
                [.. f.Chosen.Select(x => (x.Fact.Id, x.Anchor, f.Cut.Contains(x.Fact.DisplayId), x.Check))], [],
                text.Length, false, true)
            : 0;
        return new PackResult(text, facts, f.Truncated) { PushId = pushId };
    }

    private async Task<(Dictionary<long, string> ClassOf, HashSet<long>? Allowed)> PackScopeAsync(string? wanted,
        bool personalOnly, CancellationToken ct)
    {
        var orgs = await ubt.OrgsAsync(ct).ConfigureAwait(false);
        var classOf = orgs.ToDictionary(o => o.Id, o => o.DataClass == DataClass.Work ? "work" : "personal");
        HashSet<long>? allowed = personalOnly
            ? [.. orgs.Where(o => o.DataClass == DataClass.Personal).Select(o => o.Id)]
            : null;
        if (wanted is not null)
            allowed =
            [
                .. (allowed ?? [.. orgs.Select(o => o.Id)])
                    .Where(id => string.Equals(classOf[id], wanted, StringComparison.Ordinal))
            ];
        return (classOf, allowed);
    }

    private async Task<(int Epoch, HashSet<long> Already)> PackSentAsync(string? key, CancellationToken ct)
    {
        var already = new HashSet<long>();
        if (key is null)
            return (0, already);
        var (epoch, sent) = await reader.ReadAsync<MemoryDbContext, (int, List<long>)>(async (db, c) =>
        {
            var e = await EpochAsync(db, key, c).ConfigureAwait(false);
            return (e,
                await db.PushedFacts.Where(p => p.SessionKey == key && p.Epoch == e).Select(p => p.FactId)
                    .ToListAsync(c).ConfigureAwait(false));
        }, ct).ConfigureAwait(false);
        already.UnionWith(sent);
        already.UnionWith(HeldIds(key).Facts);
        return (epoch, already);
    }

    private async Task<(List<FactHit> Order, Dictionary<long, string> Anchors)> PackOrderAsync(PackQuery query,
        long? projectId, HashSet<long> already, CancellationToken ct)
    {
        var scope = OrgScope.ForProject(projectId);
        var anchors = new Dictionary<long, string>();
        var order = new List<FactHit>();
        var named = await memory.FactsInScopeAsync([.. query.FactRefs.Distinct().Take(ChunkSize)], scope, ct)
            .ConfigureAwait(false);
        Take(query.FactRefs.Distinct().Select(id => named.FirstOrDefault(f => f.Id == id)).OfType<FactHit>(),
            _ => AnchorFact);
        var (linked, linkedBy) =
            await LinkedAsync(new PushQuery("pack", query.Cwd, query.Paths, query.TaskIds, []), projectId, ct)
                .ConfigureAwait(false);
        Take(linked, id => linkedBy[id]);
        var found = await memory.FactsInScopeAsync([.. query.Found.Distinct().Take(ChunkSize)], scope, ct)
            .ConfigureAwait(false);
        Take(query.Found.Distinct().Select(id => found.FirstOrDefault(f => f.Id == id)).OfType<FactHit>(),
            _ => AnchorFind);
        return (order, anchors);

        void Take(IEnumerable<FactHit> hits, Func<long, string> anchor)
        {
            order.AddRange(hits.Where(h => !already.Contains(h.Id) && anchors.TryAdd(h.Id, anchor(h.Id))));
        }
    }

    private static Filled PackRows(List<Candidate> candidates, Dictionary<long, string> classOf, int chars)
    {
        var f = new Filled();
        foreach (var x in candidates)
        {
            IReadOnlyList<object?> row = [x.Fact.DisplayId, classOf[x.Fact.OrgId], x.Text, x.Why];
            var rowCut = x.Cut;
            if (Toon.Table(FactsTable, PackFields, [.. f.Rows, row]).Length > chars && x.Why is not null)
            {
                row = [x.Fact.DisplayId, classOf[x.Fact.OrgId], x.Text, null];
                rowCut = true;
            }

            if (Toon.Table(FactsTable, PackFields, [.. f.Rows, row]).Length > chars)
            {
                f.Left.Add(x.Fact.DisplayId);
                continue;
            }

            f.Rows.Add(row);
            f.Chosen.Add(x);
            if (rowCut)
                f.Cut.Add(x.Fact.DisplayId);
        }

        return f;
    }

    private static string PackText(Filled f)
    {
        return f.Chosen.Count == 0 ? "" : Toon.Table(FactsTable, PackFields, f.Rows) + Note(f.Cut, f.Left);
    }
}
