using AgentsHub.Atlas.Domain;
using AgentsHub.Atlas.Persistence;
using AgentsHub.Graph;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Atlas;

/// <summary>
/// For a hub that reads no Atlas sources itself: each refresh checks every view's sources against the newest push.
/// A check that cannot run is recorded as not run with its reason, never as a pass.
/// </summary>
public sealed class AtlasSourceChecks
{
    public const int MaxPage = 50;

    private readonly HubReader _reader;
    private readonly HubWriter _writer;

    /// <param name="generations">Built first: it registers the Atlas's context with the writer.</param>
    public AtlasSourceChecks(HubWriter writer, HubReader reader, AtlasGenerations generations)
    {
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        ArgumentNullException.ThrowIfNull(generations);
    }

    public async Task<IReadOnlyList<AtlasSourceCheckView>> CheckAsync(IGraphService graph, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var orgs = await LastReadsAsync(ct).ConfigureAwait(false);
        var drafts = new List<AtlasSourceCheck>();
        foreach (var (org, read) in orgs)
            foreach (var def in AtlasViews.All)
                drafts.Add(read is not { } at
                    ? NotRun(def.View, org, "no push of this organisation to check against")
                    : await CheckViewAsync(graph, def, org, at, ct).ConfigureAwait(false));

        if (drafts.Count == 0)
            return [];
        // recorded whatever the caller's token says now: the reads are done
        return await _writer.WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var db = s.Db<AtlasDbContext>();
            foreach (var d in drafts)
            {
                d.At = s.Now;
                db.SourceChecks.Add(d);
            }

            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return (IReadOnlyList<AtlasSourceCheckView>)[.. drafts.Select(View)];
        }, CancellationToken.None).ConfigureAwait(false);
    }

    // the newest push that counted each organisation: a refresh reads no source, so it never hides a change
    private Task<List<(long Org, DateTimeOffset? Read)>> LastReadsAsync(CancellationToken ct)
    {
        return _reader.ReadAsync<AtlasDbContext, List<(long, DateTimeOffset?)>>(async (db, c) =>
        {
            var rows = await db.GenerationOrgs.AsNoTracking().Where(o => o.Counted).Select(o => o.OrgId).Distinct()
                .Select(org => new
                {
                    Org = org,
                    Read = db.Generations
                        .Where(g => g.By == AtlasGeneration.ByPush &&
                                    db.GenerationOrgs.Any(o => o.GenerationId == g.Id && o.OrgId == org && o.Counted))
                        .OrderByDescending(g => g.Id).Select(g => (DateTimeOffset?)g.At).FirstOrDefault()
                })
                .OrderBy(x => x.Org).ToListAsync(c).ConfigureAwait(false);
            return [.. rows.Select(x => (x.Org, x.Read))];
        }, ct);
    }

    private static async Task<AtlasSourceCheck> CheckViewAsync(IGraphService graph, AtlasViewDef def, long org,
        DateTimeOffset generatedAt, CancellationToken ct)
    {
        try
        {
            var changed = await graph.SlotSourcesChangedAsync(def.Origins, [org], generatedAt, ct)
                .ConfigureAwait(false);
            return new AtlasSourceCheck
            {
                View = def.View.ToString(), OrgId = org,
                Outcome = changed > 0 ? AtlasSourceCheck.Changed : AtlasSourceCheck.Unchanged, SourcesChanged = changed
            };
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            // a failed read is a check that did not run, never a pass
            return NotRun(def.View, org, ex.Message);
        }
    }

    private static AtlasSourceCheck NotRun(AtlasView view, long org, string reason)
    {
        return new AtlasSourceCheck
        {
            View = view.ToString(), OrgId = org, Outcome = AtlasSourceCheck.NotRun,
            Reason = reason.Length <= 200 ? reason : reason[..200]
        };
    }

    /// <summary>Newest first, keyset by id.</summary>
    /// <exception cref="RefusedException">A limit outside 1..50.</exception>
    public Task<(IReadOnlyList<AtlasSourceCheckView> Items, bool HasMore)> PageAsync(IReadOnlyCollection<long> orgs,
        long? beforeId, int limit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        if (limit is < 1 or > MaxPage)
            throw new RefusedException($"limit {limit} is outside 1..{MaxPage}");
        var visible = orgs.Distinct().ToList();
        return _reader.ReadAsync<AtlasDbContext, (IReadOnlyList<AtlasSourceCheckView>, bool)>(async (db, c) =>
        {
            var page = await db.SourceChecks.AsNoTracking()
                .Where(x => visible.Contains(x.OrgId) && (beforeId == null || x.Id < beforeId))
                .OrderByDescending(x => x.Id).Take(limit + 1).ToListAsync(c).ConfigureAwait(false);
            return ([.. page.Take(limit).Select(View)], page.Count > limit);
        }, ct);
    }

    private static AtlasSourceCheckView View(AtlasSourceCheck x)
    {
        return new AtlasSourceCheckView(x.Id, x.At, Enum.Parse<AtlasView>(x.View), x.Outcome, x.SourcesChanged,
            x.Reason, x.OrgId);
    }
}
