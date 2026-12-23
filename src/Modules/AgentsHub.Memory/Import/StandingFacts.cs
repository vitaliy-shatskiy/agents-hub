using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Import;

/// <summary>The stored card facts a re-imported card's new facts may stand on, read once per card.</summary>
/// <remarks>Answers as a query after every save would: the lowest stored id first, then the facts this card created, in order.</remarks>
internal sealed class StandingFacts
{
    private readonly bool _closed;
    private readonly Dictionary<string, List<Fact>> _created = new(StringComparer.Ordinal);
    private readonly List<Fact> _moved = [];
    private readonly long _org;
    private readonly Dictionary<string, List<Fact>> _stored;
    private readonly FactType _type;

    private StandingFacts(Dictionary<string, List<Fact>> stored, long org, FactType type, bool closed)
    {
        (_stored, _org, _type, _closed) = (stored, org, type, closed);
    }

    /// <summary>One query for the lowest-id row of each hash.</summary>
    public static async Task<StandingFacts> ReadAsync(MemoryDbContext db, long org, FactType type, bool closed,
        IReadOnlyCollection<string> keys,
        CancellationToken ct)
    {
        var inState = db.Facts.Where(x => x.OrgId == org && x.ProjectId == null &&
                                          x.SourceKind == MemoryImporter.CardSource && x.Type == type
                                          && keys.Contains(x.NormalizedHash) &&
                                          (closed ? x.ValidTo != null : x.ValidTo == null) && x.RetireReason == null);
        var lowest = inState.GroupBy(x => x.NormalizedHash).Select(g => g.Min(x => x.Id));
        var rows = keys.Count == 0
            ? []
            : await db.Facts.AsTracking().Where(x => lowest.Contains(x.Id)).ToListAsync(ct).ConfigureAwait(false);
        return new StandingFacts(
            rows.ToDictionary(x => x.NormalizedHash, x => new List<Fact> { x }, StringComparer.Ordinal), org, type,
            closed);
    }

    public Fact? Find(string key)
    {
        return _stored.TryGetValue(key, out var stored) ? stored[0] :
            _created.TryGetValue(key, out var made) ? made[0] : null;
    }

    public void Moved(Fact fact)
    {
        _moved.Add(fact);
    }

    /// <summary>Moves made before it now count as saved.</summary>
    public void Created(Fact fact, string key)
    {
        foreach (var m in _moved.Where(Stands))
        {
            if (!_stored.TryGetValue(m.NormalizedHash, out var stored))
                _stored[m.NormalizedHash] = stored = [];
            if (!stored.Contains(m))
                stored.Insert(stored.FindIndex(x => x.Id > m.Id) is var at and >= 0 ? at : stored.Count, m);
        }

        _moved.Clear();
        if (!_created.TryGetValue(key, out var made))
            _created[key] = made = [];
        made.Add(fact);
    }

    private bool Stands(Fact f)
    {
        return f.OrgId == _org && f.ProjectId == null && f.SourceKind == MemoryImporter.CardSource && f.Type == _type
               && (f.ValidTo is not null) == _closed && f.RetireReason is null;
    }
}