using AgentsHub.Atlas;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Memory.Import;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Wire = AgentsHub.Contracts;

namespace AgentsHub.Core;

/// <summary>The last Atlas push since the hub started (in memory only), for the <c>atlas-refresh</c> outcome.</summary>
public sealed class AtlasPushLog
{
    private AtlasPushed? _last;

    public AtlasPushed? Last => Volatile.Read(ref _last);

    internal void Record(AtlasPushed pushed)
    {
        Volatile.Write(ref _last, pushed);
    }
}

public sealed record AtlasPushed(DateTimeOffset At, int Slots, int Added, int Removed, int Dropped);

/// <summary>
///     The hub's side of <c>aghub atlas push</c>: the plan (harness organisation and configured repositories) and, with
///     <c>write</c>, the snapshot written by <see cref="AtlasIngest" />. An oversized request, a bad string index or an
///     unknown organisation refuses the whole push before anything is written. A hub that reads the Atlas itself
///     (<paramref name="readsItself" />) refuses every push: one writer owns the Atlas.
/// </summary>
public sealed class AtlasPushService(
    IGraphService graph,
    IUbtService ubt,
    MemoryConfig config,
    AtlasPushLog log,
    TimeProvider time,
    bool readsItself = false,
    AtlasGenerations? generations = null,
    IWorkTermMatcher? workTerms = null,
    Func<CancellationToken, Task<Func<string, bool>?>>? cardSources = null)
{
    public async Task<Wire.AtlasPushReply> PushAsync(Wire.AtlasPushRequest r, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (readsItself)
            throw new RefusedException(
                "this hub is configured to read the Atlas itself (Atlas:LandscapeConfig is set): its atlas-refresh writes the Atlas; "
                + "unset Atlas:LandscapeConfig and restart the hub to take the owner's push");
        if (r.Format < Wire.AtlasPushLimits.Format)
            throw new RefusedException(
                $"this aghub sends Atlas push format {r.Format}, the hub takes {Wire.AtlasPushLimits.Format} (node and edge attributes): "
                + "its push would remove the attributes the hub holds; update aghub to the hub's build and push again; nothing was written");
        if (r.HarnessOrg.Length == 0)
            throw new RefusedException(
                "an Atlas push names the organisation of the harness nodes (aghub atlas push --harness-org)");
        var size = r.CalculateSize();
        if (size > Wire.AtlasPushLimits.MaxRequestBytes)
            throw new RefusedException(
                $"the Atlas snapshot is {size} bytes, over the {Wire.AtlasPushLimits.MaxRequestBytes} byte cap of one push");
        var orgs = await ubt.OrgsAsync(ct).ConfigureAwait(false);
        var harness = orgs.FirstOrDefault(o => string.Equals(o.Name, r.HarnessOrg, StringComparison.Ordinal))
                      ?? throw new NotFoundException($"organisation {r.HarnessOrg} does not exist");
        var reply = new Wire.AtlasPushReply { HarnessOrgId = harness.Id, Format = Wire.AtlasPushLimits.Format };
        var seen = new HashSet<string>(PathKeys.Comparer);
        foreach (var root in config.Roots.Where(x => x.RepoPath is not null && seen.Add(x.RepoPath)))
            if (orgs.FirstOrDefault(o => string.Equals(o.Name, root.Org, StringComparison.Ordinal)) is { } org)
                reply.Repos.Add(new Wire.AtlasPushRepo { Path = root.RepoPath!, OrgId = org.Id, Org = org.Name });
            else
                reply.Errors.Add(
                    $"{root.RepoPath}: organisation {root.Org} is not in the hub; the repository is left out");
        var rule = SessionRule(orgs);
        if (!r.Write)
        {
            reply.AtlasEdges = await AtlasIngest.LiveEdgesAsync(graph, ct).ConfigureAwait(false);
            if (rule is not null)
                foreach (var (key, stamp) in await SessionStampsAsync(rule, orgs,
                             [.. reply.Repos.Select(x => (x.Path, x.OrgId))], harness.Id, ct).ConfigureAwait(false))
                    reply.SessionStamps[key] = stamp;
            return reply;
        }

        var snapshot = Decode(r, orgs.Select(o => o.Id).ToHashSet(), harness.Id);
        // one push = one generation, written after the slots; a push refused before writing writes none
        AtlasIngestResult result;
        if (generations is not null)
        {
            // slots parsed from memory cards are counted apart, so a scope that does not see a card does not count it
            var (ingested, generation) = await generations.IngestAsync(graph, snapshot, r.Problems, r.Notes, ctx, ct,
                    r.AllowLargeDrop, rule, await CardSourcesAsync(ct).ConfigureAwait(false))
                .ConfigureAwait(false);
            (result, reply.GenerationId, reply.GeneratedUnixMs) =
                (ingested, generation.Id, generation.At.ToUnixTimeMilliseconds());
        }
        else
        {
            result = await AtlasIngest.IngestAsync(graph, snapshot, ctx, ct, r.AllowLargeDrop, sessionOrgs: rule)
                .ConfigureAwait(false);
        }

        log.Record(new AtlasPushed(time.GetUtcNow(), result.Slots, result.Added, result.Removed, result.Dropped));
        reply.Slots = result.Slots;
        reply.EdgesAdded = result.Added;
        reply.EdgesRemoved = result.Removed;
        reply.SlotsDropped = result.Dropped;
        reply.Errors.Add(result.Errors);
        return reply;
    }

    /// <summary>Whether a slot's source is a memory card; null without the rule.</summary>
    private async Task<Func<string, bool>?> CardSourcesAsync(CancellationToken ct)
    {
        return cardSources is null ? null : await cardSources(ct).ConfigureAwait(false);
    }

    /// <summary>
    ///     The session summaries' organisation rule, the facts' work-term rule (the stricter organisation wins, an unknown
    ///     one counts as work); null without the matcher, and the push then writes no summary.
    /// </summary>
    private SessionOrgRule? SessionRule(IReadOnlyList<OrgView> orgs)
    {
        if (workTerms is null)
            return null;
        var classOf = orgs.ToDictionary(o => o.Id, o => o.DataClass);
        return (slotOrg, words) =>
        {
            if (workTerms.MatchedOrg(words) is not { } name)
                return slotOrg;
            var term = orgs.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase))?.Id
                       ?? throw new RefusedException(
                           $"work term organisation '{name}' does not exist; fix Memory:WorkTerms");
            return classOf.GetValueOrDefault(term, DataClass.Work) > classOf.GetValueOrDefault(slotOrg, DataClass.Work)
                ? term
                : slotOrg;
        };
    }

    /// <summary>
    ///     The stamps of the held session summaries, withheld where the rule now decides a stricter organisation, so the
    ///     push sends the section again and the ingest moves it.
    /// </summary>
    private async Task<IReadOnlyList<(string Key, string Stamp)>> SessionStampsAsync(SessionOrgRule rule,
        IReadOnlyList<OrgView> orgs,
        IReadOnlyList<(string Path, long OrgId)> repos, long harnessOrg, CancellationToken ct)
    {
        var classOf = orgs.ToDictionary(o => o.Id, o => o.DataClass);
        var roots = repos.Select(x => (Prefix: (PathKeys.Canonical(x.Path) ?? x.Path).TrimEnd('/') + "/", x.OrgId))
            .OrderByDescending(x => x.Prefix.Length).ToList();
        var held = await graph
            .SessionTextsAsync([.. orgs.Select(o => o.Id)], GraphService.MaxSessionTexts, ct, withReferences: true)
            .ConfigureAwait(false);
        var stamps = new List<(string, string)>();
        foreach (var s in held)
        {
            if (s.Json is null || AtlasSessions.StampOf(s.Json) is not { } stamp)
                continue;
            var root = roots.FirstOrDefault(x => s.Ref.Key.StartsWith(x.Prefix, PathKeys.Comparison)) is
            { Prefix: not null } found
                ? found.OrgId
                : harnessOrg;
            long decided;
            try
            {
                decided = rule(root,
                    AtlasSessions.Words(s.Label, s.Json,
                        (s.References ?? []).Select(x => (x.Kind, x.Key, (string?)x.Label))));
            }
            catch (RefusedException)
            {
                continue; // undecidable now: sent again, and the ingest names why
            }

            // a stricter or equally strict organisation than held: sent again; a less strict one never moves it back
            if (decided != s.OrgId && classOf.GetValueOrDefault(decided, DataClass.Work) >=
                classOf.GetValueOrDefault(s.OrgId, DataClass.Work))
                continue;
            stamps.Add((s.Ref.Key, stamp));
        }

        return stamps;
    }

    /// <summary>The snapshot the request carries, every string by its index into <c>strings</c>.</summary>
    /// <exception cref="RefusedException">An index out of range, or an organisation the hub does not hold.</exception>
    public static AtlasSnapshot Decode(Wire.AtlasPushRequest r, IReadOnlySet<long> orgIds, long harnessOrgId)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(orgIds);
        var trees = r.Trees.Select(t => new IndexRoot(S(t.Path), Org(t.OrgId))).ToList();
        var kept = r.Kept.Select(t => new IndexRoot(S(t.Path), Org(t.OrgId))).ToList();
        var slots = r.Slots.Select(s => new AtlasSlot(Org(s.OrgId), S(s.Origin), S(s.SourcePath),
            [
                .. s.Edges.Select(e => new EdgeDraft(new NodeRef(S(e.FromKind), S(e.FromKey)), S(e.Kind),
                    new NodeRef(S(e.ToKind), S(e.ToKey)),
                    e.HasConfidence ? e.Confidence : 1, e.Line > 0 ? e.Line : null, e.HasAttrs ? S(e.Attrs) : null))
            ],
            [
                .. s.Nodes.Select(n => new NodeDraft(new NodeRef(S(n.Kind), S(n.Key)), S(n.Label),
                    n.HasUnresolved ? n.Unresolved : null))
            ],
            s.Keep,
            [
                .. s.Attrs.Select(a =>
                    new NodeAttrDraft(new NodeRef(S(a.Kind), S(a.Key)), S(a.Json), a.Line > 0 ? a.Line : null))
            ])).ToList();
        return new AtlasSnapshot(trees, slots, 0, [], [], [], kept, harnessOrgId);

        string S(int i)
        {
            return i >= 0 && i < r.Strings.Count
                ? r.Strings[i]
                : throw new RefusedException(
                    $"string index {i} is out of range: the snapshot holds {r.Strings.Count} strings");
        }

        long Org(long id)
        {
            return orgIds.Contains(id) ? id : throw new RefusedException($"organisation id {id} is not in the hub");
        }
    }
}