using System.Globalization;
using System.Reflection;
using System.Text.Json;
using AgentsHub.Graph;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Memory.Push;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory;

/// <summary>The fact store over the hub database: writes through <see cref="HubWriter"/> and the change log (D67). A fact is retired, never deleted.</summary>
public sealed partial class MemoryService : IMemoryService
{
    private const string OwnerAgent = "owner";
    private const int MaxLimit = 200;
    private const int MaxSearchLimit = 50;
    private const int MaxLines = 3;

    /// <summary>SQL predicate: which live facts a scope sees (D100).</summary>
    /// <remarks>
    /// <see cref="VisibleTo"/> is the same rule for retired facts too, held equal by a test. No project: the facts of <c>$orgs</c>. A
    /// project: its facts, its organisation's facts in no card, and facts in cards its directories (or its organisation's project-less
    /// ones) show; a work project also sees personal <c>user</c> and <c>feedback</c> cards.
    /// </remarks>
    private const string InScope = """
                                   f.ValidTo IS NULL
                                     AND (($projectId IS NULL AND f.OrgId IN (SELECT value FROM json_each($orgs))) OR f.ProjectId = $projectId OR (f.ProjectId IS NULL AND (
                                           (f.OrgId = $projectOrg AND NOT EXISTS (SELECT 1 FROM mem_CardFact cf WHERE cf.FactId = f.Id AND cf.IsRemoved = 0))
                                           OR EXISTS (SELECT 1 FROM mem_CardFact cf
                                                      JOIN mem_CardVisibility v ON v.CardId = cf.CardId AND v.IsRemoved = 0
                                                      JOIN mem_Directory d ON d.Id = v.DirectoryId
                                                      WHERE cf.FactId = f.Id AND cf.IsRemoved = 0
                                                        AND (d.ProjectId = $projectId OR (d.ProjectId IS NULL AND d.OrgId = $projectOrg)))))
                                       OR ($workProject = 1 AND f.OrgId IN (SELECT value FROM json_each($personal))
                                           AND EXISTS (SELECT 1 FROM mem_CardFact cf JOIN mem_Card k ON k.Id = cf.CardId
                                                       WHERE cf.FactId = f.Id AND cf.IsRemoved = 0 AND k.Type IN ('User', 'Feedback')
                                                         AND k.OrgId IN (SELECT value FROM json_each($personal)))))
                                   """;

    private const string SearchSql = $"""
                                      SELECT f.Id, snippet(mem_FactFts, -1, '[', ']', '...', 12), mem_FactFts.rank, f.IsStale, f.UpdatedAt, f.Text, f.ValidFrom
                                      FROM mem_FactFts JOIN mem_Fact f ON f.Id = mem_FactFts.rowid
                                      WHERE mem_FactFts MATCH $query AND {InScope}
                                      ORDER BY mem_FactFts.rank, f.Id
                                      LIMIT $limit
                                      """;

    // snippet() refuses a window function beside it, so the total is a separate count, run only when the page is full
    private const string CountSql = $"""
                                     SELECT count(*) FROM mem_FactFts JOIN mem_Fact f ON f.Id = mem_FactFts.rowid
                                     WHERE mem_FactFts MATCH $query AND {InScope}
                                     """;

    private const string InScopeSql = $"""
                                       SELECT f.Id, f.Text, 0.0, f.IsStale, f.UpdatedAt, f.Text, f.ValidFrom
                                       FROM mem_Fact f
                                       WHERE f.Id IN (SELECT value FROM json_each($ids)) AND {InScope}
                                       ORDER BY f.Id
                                       """;

    /// <summary>How a stale reason set by a registered check starts (<c>check file-exists: ...</c>).</summary>
    internal const string CheckMark = "check ";

    private static readonly string FactEntity = typeof(Fact).GetCustomAttribute<LogEntityAttribute>()!.Name;

    /// <summary>The default of <c>Memory:CheckOverdueMinutes</c> (D143).</summary>
    public static readonly TimeSpan DefaultCheckOverdue = TimeSpan.FromMinutes(120);

    private readonly TimeSpan _agingAfter;
    private readonly int _agingSpreadDays;
    private readonly FactCascade _cascade;
    private readonly TimeSpan _checkOverdue;
    private readonly ICheckRegistry? _checks;
    private readonly DefaultChecks? _defaults;
    private readonly IGraphService? _graph;
    private readonly HubReader _reader;
    private readonly TimeProvider _time;
    private readonly TriggerLimits _triggerLimits;
    private readonly IUbtService _ubt;
    private readonly IWorkTermMatcher _workTerms;

    private readonly HubWriter _writer;

    /// <param name="checks">Without it, a fact naming a check is refused.</param>
    /// <param name="time">The clock for "needs check" and aging; the system clock when null.</param>
    /// <param name="defaults">The check a new fact gets when none is named; null: none.</param>
    /// <param name="graph">Holds the citations; without it no fact counts as cited.</param>
    public MemoryService(HubWriter writer, HubReader reader, IUbtService ubt, IWorkTermMatcher workTerms,
        ICheckRegistry? checks = null,
        TimeProvider? time = null, TimeSpan? checkOverdue = null, DefaultChecks? defaults = null,
        IGraphService? graph = null, TimeSpan? agingAfter = null,
        int? agingSpreadDays = null, FactCascade? cascade = null, TriggerLimits? triggerLimits = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentOutOfRangeException.ThrowIfNegative(agingSpreadDays ?? 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(agingSpreadDays ?? 0, FactAging.MaxSpreadDays);
        _writer = writer;
        _reader = reader;
        _ubt = ubt;
        _workTerms = workTerms;
        _checks = checks;
        _time = time ?? TimeProvider.System;
        _checkOverdue = checkOverdue ?? DefaultCheckOverdue;
        _defaults = defaults;
        _graph = graph;
        _agingAfter = agingAfter ?? TimeSpan.FromDays(FactAging.DefaultUnusedDays);
        _agingSpreadDays = agingSpreadDays ?? FactAging.DefaultSpreadDays;
        _cascade = cascade ?? new FactCascade();
        _triggerLimits = triggerLimits ?? TriggerLimits.Default;
        writer.Register<MemoryDbContext>(o => new MemoryDbContext(o));
    }

    public Task<FactView> AddFactAsync(NewFact f, ChangeContext ctx, CancellationToken ct)
    {
        return AddFactAsync(f, false, ctx, ct);
    }

    public async Task<FactView> AddFactAsync(NewFact f, bool refuseTwin, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(ctx);
        ValidText(f.Text);
        var why = Field(f.Why, "why");
        var how = Field(f.HowToApply, "how to apply");
        var kind = Clear(f.Kind);
        ValidKind(kind);
        var checkId = Clear(f.CheckId);
        ValidCheck(checkId, f.CheckArgs);
        var (triggerTool, triggerMatch) = (Clear(f.TriggerTool), Clear(f.TriggerMatch));
        ValidTrigger(triggerTool, triggerMatch);
        ValidAudience(triggerTool, f.TriggerSubagents);
        var (orgs, orgId) = await OrgOfAsync(f, why, how, ct).ConfigureAwait(false);
        // a named check wins, else the default for the fact's one citation; it reads files and may run git, so before the write
        var check = (Id: checkId, Args: checkId is null ? null : f.CheckArgs);
        if (checkId is null && _defaults is not null)
        {
            string? cardPath = null;
            if (f.Card is { } named)
                try
                {
                    cardPath = await ReadAsync(
                            async (db, c) => (await CardAsync(db, named, c).ConfigureAwait(false)).RealPath, ct)
                        .ConfigureAwait(false);
                }
                catch (RefusedException)
                {
                    // no such card, or an ambiguous slug: the write refuses it with this reason
                }

            if (await _defaults.ProposeAsync(f.Text, why, how, _defaults.RepoOf(cardPath), ct).ConfigureAwait(false) is
                { CheckId: { } id } d)
                check = (id, d.CheckArgs);
        }

        return await WriteAsync(ctx, async (db, now, c) =>
        {
            Card? card = null;
            var factOrg = orgId;
            if (f.Card is { } cardRef)
            {
                card = await CardAsync(db, cardRef, c).ConfigureAwait(false);
                if (card.IsArchived)
                    throw new RefusedException($"card {card.Slug} is archived: its facts are history");
                await RefuseShadowAsync(db, [card.Id], $"card {card.Slug}", c).ConfigureAwait(false);
                await RefuseUnwritableAsync(db, [card.Id], orgId, orgs, "the fact", c).ConfigureAwait(false);
                // a fact in a work card is work data, and a card holding a work fact is work-class
                factOrg = Strictest(card.OrgId, orgId, orgs); // the card's organisation wins a tie
                card.OrgId = Strictest(card.OrgId, factOrg, orgs);
            }

            var hash = FactNormalizer.Hash(f.Text, why, how);
            if (refuseTwin)
            {
                // the twin is re-read in the writer's transaction: a concurrent add may have landed since the caller looked
                var twin = await db.Facts
                    .Where(x => x.OrgId == factOrg && x.ValidTo == null && x.NormalizedHash == hash)
                    .OrderBy(x => x.Id).Select(x => new { x.Id, x.Revision }).FirstOrDefaultAsync(c)
                    .ConfigureAwait(false);
                if (twin is not null)
                    throw new RefusedException(
                        $"duplicate of F-{twin.Id}: update it with aghub fact update F-{twin.Id} --rev {twin.Revision}, or add with --force");
            }

            var fact = new Fact
            {
                OrgId = factOrg,
                ProjectId = f.ProjectId,
                Type = f.Type,
                Kind = kind,
                Text = f.Text,
                Why = why,
                HowToApply = how,
                NormalizedHash = hash,
                ValidFrom = now,
                SourceKind = ctx.Agent == OwnerAgent ? "owner" : "agent",
                SourceRef = ctx.Session,
                CheckId = check.Id,
                CheckArgs = check.Args,
                TriggerTool = triggerTool,
                TriggerMatch = triggerMatch,
                TriggerSubagents = f.TriggerSubagents,
                ExpiresAt = f.ExpiresAt,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Facts.Add(fact);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            if (card is not null)
            {
                // ordinals are never reused: a removed position may still have its layout in the card's body plan
                var last = await db.CardFacts.Where(x => x.CardId == card.Id).MaxAsync(x => (int?)x.Ordinal, c)
                    .ConfigureAwait(false);
                db.CardFacts.Add(new CardFact
                { CardId = card.Id, FactId = fact.Id, OrgId = factOrg, Ordinal = (last ?? -1) + 1 });
                await db.SaveChangesAsync(c).ConfigureAwait(false);
            }

            return await ViewAsync(db, fact, c).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<FactView> UpdateFactAsync(FactRef r, FactPatch p, long expectedRevision, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.Text is not null)
            ValidText(p.Text);
        if (p is { ExpiresAt: not null, NoExpiry: true })
            throw new RefusedException("set the expiry or clear it, not both");
        var patchWhy = p.Why is null ? null : Field(p.Why, "why") ?? "";
        var patchHow = p.HowToApply is null ? null : Field(p.HowToApply, "how to apply") ?? "";
        if (!string.IsNullOrEmpty(p.Kind))
            ValidKind(p.Kind);
        var orgs = await _ubt.OrgsAsync(ct).ConfigureAwait(false);
        return await WriteAsync(ctx, async (db, now, c) =>
        {
            var fact = await FactAsync(db, r, c).ConfigureAwait(false);
            if (fact.Revision != expectedRevision)
                throw new ConcurrencyConflictException(FactEntity, fact.Id, currentRevision: fact.Revision);
            if (fact.ValidTo is not null)
                throw new RefusedException($"{r} is retired");
            // refused even for a patch that changes nothing: in a shadow directory the hub writes nothing to a card's fact
            await RefuseShadowAsync(db, await CardIdsAsync(db, fact.Id, c).ConfigureAwait(false), r.ToString(), c)
                .ConfigureAwait(false);
            var text = p.Text ?? fact.Text;
            var why = patchWhy is null ? fact.Why : Clear(patchWhy);
            var how = patchHow is null ? fact.HowToApply : Clear(patchHow);
            var kind = p.Kind is null ? fact.Kind : Clear(p.Kind);
            var checkId = p.CheckId is null ? fact.CheckId : Clear(p.CheckId);
            var checkArgs = checkId is null ? null : p.CheckArgs ?? fact.CheckArgs;
            var expiresAt = p.NoExpiry ? null : p.ExpiresAt ?? fact.ExpiresAt;
            // the check is validated with the arguments it will run with, whichever of the two the patch changed
            if (!string.Equals(checkId, fact.CheckId, StringComparison.Ordinal) ||
                !string.Equals(checkArgs, fact.CheckArgs, StringComparison.Ordinal))
                ValidCheck(checkId, checkArgs);
            // an empty tool clears the trigger, match included; a match alone replaces the existing trigger's
            var triggerTool = p.TriggerTool is null ? fact.TriggerTool : Clear(p.TriggerTool);
            var triggerMatch = triggerTool is null ? null : Clear(p.TriggerMatch) ?? fact.TriggerMatch;
            if (!Same(triggerTool, fact.TriggerTool) || !Same(triggerMatch, fact.TriggerMatch))
                ValidTrigger(triggerTool, triggerMatch);
            else if (triggerTool is null && Clear(p.TriggerMatch) is { } alone)
                ValidTrigger(null,
                    alone); // a match for a fact with no trigger and no tool given: refused, never dropped
            // the audience goes with the trigger: cleared with it, and not settable without one
            if (triggerTool is null && p.TriggerSubagents == true)
                ValidAudience(null, true);
            var triggerSubagents = triggerTool is not null && (p.TriggerSubagents ?? fact.TriggerSubagents);

            var (textChanged, whyChanged, howChanged) =
                (!Same(text, fact.Text), !Same(why, fact.Why), !Same(how, fact.HowToApply));
            var wording = textChanged || whyChanged || howChanged;
            if (!wording && Same(kind, fact.Kind) && Same(checkId, fact.CheckId) && Same(checkArgs, fact.CheckArgs)
                && Same(triggerTool, fact.TriggerTool) && Same(triggerMatch, fact.TriggerMatch) &&
                triggerSubagents == fact.TriggerSubagents
                && expiresAt == fact.ExpiresAt)
                return await ViewAsync(db, fact, c).ConfigureAwait(false); // nothing to change: no row, no log row
            if (!wording)
            {
                // CheckedAt answers for the check it ran: another check, or other arguments, has not run yet (D143)
                if (!SameCheck(checkId, checkArgs, fact.CheckId, fact.CheckArgs))
                    fact.CheckedAt = null;
                (fact.Kind, fact.CheckId, fact.CheckArgs, fact.TriggerTool, fact.TriggerMatch, fact.TriggerSubagents,
                        fact.ExpiresAt, fact.UpdatedAt) =
                    (kind, checkId, checkArgs, triggerTool, triggerMatch, triggerSubagents, expiresAt, now);
                await db.SaveChangesAsync(c).ConfigureAwait(false);
                return await ViewAsync(db, fact, c).ConfigureAwait(false);
            }

            var next = await SupersedeAsync(db, fact, text, why, how, kind, checkId, checkArgs,
                (triggerTool, triggerMatch, triggerSubagents), expiresAt, ctx, now, orgs,
                r.ToString(), c).ConfigureAwait(false);
            return await ViewAsync(db, next, c).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>No expected revision: the one the transaction reads.</summary>
    public Task RetireFactAsync(FactRef r, string? reason, ChangeContext ctx, CancellationToken ct)
    {
        return RetireAsync(r, reason, null, ctx, ct);
    }

    public Task<FactView> GetFactAsync(FactRef r, CancellationToken ct)
    {
        return ReadAsync(
            async (db, c) =>
                await ViewAsync(db, await FactAsync(db, r, c).ConfigureAwait(false), c).ConfigureAwait(false), ct);
    }

    public async Task<FactPage> ListFactsAsync(FactQuery q, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(q);
        if (q.Limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {q.Limit} is outside 1..{MaxLimit}");
        var scope = await ScopeAsync(q.Scope, ct).ConfigureAwait(false);
        if (!q.AgedOnly)
            return await PageAsync(q, scope, null, ct).ConfigureAwait(false);
        // aging needs usage and citations, so every live, fresh match after the cursor is evaluated, then the page is read by id;
        // the remaining count is exact
        var candidates = await ReadAsync(async (db, c) =>
            await (await FilteredAsync(db, q, scope, c).ConfigureAwait(false))
                .Where(f => f.ValidTo == null && !f.IsStale && f.Id > q.AfterId)
                .OrderBy(f => f.Id).Select(f => f.Id).ToListAsync(c).ConfigureAwait(false), ct).ConfigureAwait(false);
        var aged = await AgedAsync(candidates, ct).ConfigureAwait(false);
        var hits = candidates.Where(aged.ContainsKey).ToList();
        var page = await PageAsync(q with { AfterId = 0 }, scope, [.. hits.Take(q.Limit)], ct).ConfigureAwait(false);
        return new FactPage([.. page.Facts.Select(f => f with { AgedSince = aged[f.Id] })],
            hits.Count - page.Facts.Count);
    }

    public async Task<StandingFacts> StandingFactsAsync(OrgScope scope, int limit, CancellationToken ct)
    {
        if (limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxLimit}");
        var bound = await ScopeAsync(scope, ct).ConfigureAwait(false);
        var standing = await ReadAsync(async (db, c) =>
        {
            // one read on a session start; the count runs only when there are more facts than the page holds
            var facts = VisibleTo(db,
                db.Facts.AsNoTracking().Where(f => f.Kind == FactKinds.Standing && f.ValidTo == null), bound);
            var page = await facts.OrderBy(f => f.Id).Select(f => new { f.Id, f.Text, f.IsStale }).Take(limit + 1)
                .ToListAsync(c).ConfigureAwait(false);
            var more = page.Count > limit ? await facts.CountAsync(c).ConfigureAwait(false) - limit : 0;
            return new StandingFacts(
            [
                .. page.Take(limit).Select(f => new StandingFact(f.Id, new FactRef(f.Id).ToString(), f.Text, f.IsStale))
            ], more);
        }, ct).ConfigureAwait(false);
        // an aged fact shows check: like a stale one
        var aged = await AgedAsync([.. standing.Facts.Select(f => f.Id)], ct).ConfigureAwait(false);
        return aged.Count == 0
            ? standing
            : standing with
            {
                Facts = [.. standing.Facts.Select(f => aged.ContainsKey(f.Id) ? f with { IsStale = true } : f)]
            };
    }

    public Task<string?> SessionGoalAsync(string sessionKey, CancellationToken ct)
    {
        return ReadAsync(async (db, c) => await db.PushTurns.AsNoTracking().Where(t => t.SessionKey == sessionKey)
            .Select(t => t.Goal)
            .FirstOrDefaultAsync(c).ConfigureAwait(false), ct);
    }

    public async Task<IReadOnlyList<long>> VisibleFactsAsync(IReadOnlyList<long> factIds, OrgScope scope,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(factIds);
        if (factIds.Count > MaxLimit + 1)
            throw new RefusedException($"{factIds.Count} ids are more than {MaxLimit + 1}");
        if (factIds.Count == 0)
            return [];
        var bound = await ScopeAsync(scope, ct).ConfigureAwait(false);
        var ids = factIds.Distinct().ToList();
        return await ReadAsync<IReadOnlyList<long>>(async (db, c) =>
                await VisibleTo(db, db.Facts.Where(f => ids.Contains(f.Id)), bound).Select(f => f.Id).OrderBy(id => id)
                    .ToListAsync(c).ConfigureAwait(false),
            ct).ConfigureAwait(false);
    }

    /// <remarks>The view's cards are those showing the fact now: the log holds no card positions of that time.</remarks>
    public Task<FactView?> FactAsOfAsync(FactRef r, DateTimeOffset at, CancellationToken ct)
    {
        return ReadAsync(async (db, c) =>
        {
            var fact = await FactAsync(db, r, c).ConfigureAwait(false);
            var row = await ChangeLogReader.LatestAtAsync(Connection(db), FactEntity, fact.Id, at, c)
                .ConfigureAwait(false);
            if (row is null)
                return null;
            return (FactView?)await ViewAsync(db, ChangeLogReader.Materialize<Fact>(db.Model, row.After), c)
                .ConfigureAwait(false);
        }, ct);
    }

    public Task MarkStaleAsync(IReadOnlyList<long> factIds, string reason, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(factIds);
        if (string.IsNullOrWhiteSpace(reason))
            throw new RefusedException("a stale mark needs a reason");
        if (factIds.Count == 0)
            return Task.CompletedTask;
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var ids = await LiveSuccessorsAsync(db, factIds.Distinct().ToList(), c).ConfigureAwait(false);
            // the reason joins the ones the fact is already stale for (each source clears only its own); one it holds is no write
            foreach (var f in await db.Facts.Where(f => ids.Contains(f.Id) && f.ValidTo == null).ToListAsync(c)
                         .ConfigureAwait(false))
                if (FactFreshness.Add(f, reason, now))
                    f.UpdatedAt = now;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct);
    }

    public Task MarkVerifiedAsync(long factId, DateTimeOffset at, ChangeContext ctx, CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var fact = await FactAsync(db, new FactRef(factId), c).ConfigureAwait(false);
            if (fact.ValidTo is not null)
                throw new RefusedException($"F-{factId} is retired");
            (fact.IsStale, fact.StaleReason, fact.StaleAt, fact.VerifiedAt, fact.UpdatedAt) =
                (false, null, null, at, now);
            FactCascade.Clear(fact);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct);
    }

    public Task MarkCheckedAsync(long factId, DateTimeOffset at, ChangeContext ctx, CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var fact = await FactAsync(db, new FactRef(factId), c).ConfigureAwait(false);
            if (fact.ValidTo is not null)
                throw new RefusedException($"F-{factId} is retired");
            // a check that holds clears only check reasons: a drifted citation is still to be looked at
            FactFreshness.Remove(fact, r => r.StartsWith(CheckMark, StringComparison.Ordinal));
            (fact.VerifiedAt, fact.CheckedAt, fact.UpdatedAt) = (at, at, now);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct);
    }

    public async Task MergeFactsAsync(FactRef keep, FactRef drop, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.Agent != OwnerAgent)
            throw new RefusedException("only the owner merges facts");
        if (keep.Id == drop.Id)
            throw new RefusedException($"{keep} cannot merge into itself");
        var orgs = await _ubt.OrgsAsync(ct).ConfigureAwait(false);
        await WriteAsync(ctx, async (db, now, c) =>
        {
            var kept = await FactAsync(db, keep, c).ConfigureAwait(false);
            var dropped = await FactAsync(db, drop, c).ConfigureAwait(false);
            if (kept.OrgId != dropped.OrgId)
                throw new RefusedException(
                    $"{keep} and {drop} belong to two organisations; facts never merge across them (D96)");
            if (kept.ValidTo is not null || dropped.ValidTo is not null)
                throw new RefusedException($"{(kept.ValidTo is not null ? keep : drop)} is retired");
            if (kept.Type != dropped.Type)
                throw new RefusedException(
                    $"{keep} is {kept.Type} and {drop} is {dropped.Type}: facts merge within one type");
            if (kept.ProjectId != dropped.ProjectId)
                throw new RefusedException(
                    $"{keep} and {drop} belong to two projects: a merge would change who sees them");
            // a merge is allowed in shadow: it changes no wording and writes no file. The kept fact must be writable into the dropped
            // fact's cards, or they would never show the merge
            await RefuseUnwritableAsync(db, await CardIdsAsync(db, dropped.Id, c).ConfigureAwait(false), null, orgs,
                    $"merging {drop} into {keep}", c)
                .ConfigureAwait(false);
            // every card of the dropped fact shows the kept one in the card's own words, so no card's bytes change (D93)
            foreach (var cf in await db.CardFacts.Where(x => x.FactId == dropped.Id && !x.IsRemoved).ToListAsync(c)
                         .ConfigureAwait(false))
            {
                cf.TextVariant ??= Variant(dropped.Text, kept.Text);
                cf.WhyVariant ??= Variant(dropped.Why, kept.Why);
                cf.HowVariant ??= Variant(dropped.HowToApply, kept.HowToApply);
                cf.FactId = kept.Id;
            }

            // the kept fact inherits what made the dropped one stale and its check; when both have a check the kept one's stays and the
            // retire reason names the other
            var lostCheck = kept.CheckId is not null && dropped.CheckId is not null
                                                     && !(string.Equals(kept.CheckId, dropped.CheckId,
                                                         StringComparison.Ordinal) && string.Equals(kept.CheckArgs,
                                                         dropped.CheckArgs, StringComparison.Ordinal));
            if (FactFreshness.Carry(dropped, kept, merge: true))
                kept.UpdatedAt = now;
            dropped.ValidTo = now;
            dropped.MergedIntoId = kept.Id;
            dropped.RetireReason = lostCheck
                ? $"merged into {keep}; its check {dropped.CheckId} was not kept: {keep} has its own ({kept.CheckId})"
                : $"merged into {keep}";
            dropped.UpdatedAt = now;
            // facts naming the dropped id are marked; the kept fact is its successor and never marked
            await _cascade.MarkAsync(db, [dropped], now, c).ConfigureAwait(false);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct).ConfigureAwait(false);

        static string? Variant(string? own, string? kept)
        {
            return own is not null && !string.Equals(own, kept, StringComparison.Ordinal) ? own : null;
        }
    }

    public async Task<IReadOnlyList<FactHit>> SearchFactsAsync(string query, OrgScope scope, int limit,
        CancellationToken ct)
    {
        return (await SearchFactsPageAsync(query, scope, limit, ct).ConfigureAwait(false)).Hits;
    }

    public async Task<FactSearchPage> SearchFactsPageAsync(string query, OrgScope scope, int limit,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query))
            throw new RefusedException("query is required");
        if (limit is < 1 or > MaxSearchLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxSearchLimit}");
        var match = FtsQuery(query);
        if (match.Length == 0)
            throw new RefusedException("query holds no words");
        var (hits, total) = await HitsAsync(true, cmd =>
        {
            cmd.Parameters.AddWithValue("$query", match);
            cmd.Parameters.AddWithValue("$limit", limit);
        }, scope, ct).ConfigureAwait(false);
        return new FactSearchPage(hits, (int)Math.Max(0, total - hits.Count));
    }

    public async Task<IReadOnlyList<FactHit>> FactsInScopeAsync(IReadOnlyList<long> factIds, OrgScope scope,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(factIds);
        if (factIds.Count > MaxSearchLimit)
            throw new RefusedException($"{factIds.Count} ids are more than {MaxSearchLimit}");
        if (factIds.Count == 0)
            return [];
        var ids = JsonSerializer.Serialize(factIds.Distinct());
        return (await HitsAsync(false, cmd => cmd.Parameters.AddWithValue("$ids", ids), scope, ct)
            .ConfigureAwait(false)).Hits;
    }

    public Task<IReadOnlyDictionary<long, string?>> StaleReasonsAsync(IReadOnlyList<long> factIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(factIds);
        var ids = factIds.Distinct().ToList();
        return ReadAsync<IReadOnlyDictionary<long, string?>>(async (db, c) => ids.Count == 0
            ? new Dictionary<long, string?>()
            : await db.Facts.Where(f => ids.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.StaleReason, c)
                .ConfigureAwait(false), ct);
    }

    /// <summary>The wording change of an update: retires <paramref name="fact"/> and writes its successor in the same cards and positions.</summary>
    private async Task<Fact> SupersedeAsync(MemoryDbContext db, Fact fact, string text, string? why, string? how,
        string? kind, string? checkId,
        string? checkArgs, (string? Tool, string? Match, bool Subagents) trigger, DateTimeOffset? expiresAt,
        ChangeContext ctx, DateTimeOffset now, IReadOnlyList<OrgView> orgs,
        string what, CancellationToken c)
    {
        var (textChanged, whyChanged, howChanged) =
            (!Same(text, fact.Text), !Same(why, fact.Why), !Same(how, fact.HowToApply));
        var nextOrg = WorkClass(fact.OrgId, text, why, how, orgs);
        await RefuseUnwritableAsync(db, await CardIdsAsync(db, fact.Id, c).ConfigureAwait(false), nextOrg, orgs, what,
            c).ConfigureAwait(false);
        var next = new Fact
        {
            OrgId = nextOrg,
            ProjectId = fact.ProjectId,
            Type = fact.Type,
            Kind = kind,
            Text = text,
            Why = why,
            HowToApply = how,
            NormalizedHash = FactNormalizer.Hash(text, why, how),
            ValidFrom = now,
            SourceKind = ctx.Agent == OwnerAgent ? "owner" : "agent",
            SourceRef = ctx.Session,
            SupersedesId = fact.Id,
            CheckId = checkId,
            CheckArgs = checkArgs,
            // CheckedAt carries over only when the same check with the same arguments stays
            CheckedAt = SameCheck(checkId, checkArgs, fact.CheckId, fact.CheckArgs) ? fact.CheckedAt : null,
            // a rule keeps its trigger through a new wording
            TriggerTool = trigger.Tool,
            TriggerMatch = trigger.Match,
            TriggerSubagents = trigger.Subagents,
            ExpiresAt = expiresAt,
            CreatedAt = now,
            UpdatedAt = now
        };
        // an edit is not a verification: the new fact keeps every stale reason
        FactFreshness.CarryReasons(fact, next);
        fact.ValidTo = now;
        fact.RetireReason = SupersededReason;
        fact.UpdatedAt = now;
        db.Facts.Add(next);
        await db.SaveChangesAsync(c).ConfigureAwait(false);
        // cards show the new fact at the same positions; an unchanged field keeps each card's own wording, and a card now holding work
        // data is work-class
        var rows = await db.CardFacts.Where(x => x.FactId == fact.Id && !x.IsRemoved).ToListAsync(c)
            .ConfigureAwait(false);
        var cardIds = rows.Select(x => x.CardId).Distinct().ToList();
        var cards = await db.Cards.Where(x => cardIds.Contains(x.Id)).ToListAsync(c).ConfigureAwait(false);
        foreach (var cf in rows)
        {
            cf.FactId = next.Id;
            cf.OrgId = Strictest(cf.OrgId, next.OrgId, orgs);
            if (textChanged)
                cf.TextVariant = null;
            if (whyChanged)
                cf.WhyVariant = null;
            if (howChanged)
                cf.HowVariant = null;
        }

        foreach (var card in cards)
            card.OrgId = Strictest(card.OrgId, next.OrgId, orgs);
        // facts naming the old words are marked in this same write
        await _cascade.MarkAsync(db, [fact], now, c).ConfigureAwait(false);
        await db.SaveChangesAsync(c).ConfigureAwait(false);
        return next;
    }

    private async Task RetireAsync(FactRef r, string? reason, long? expectedRevision, ChangeContext ctx,
        CancellationToken ct)
    {
        var orgs = await _ubt.OrgsAsync(ct).ConfigureAwait(false);
        await WriteAsync(ctx, async (db, now, c) =>
        {
            var fact = await FactAsync(db, r, c).ConfigureAwait(false);
            if (expectedRevision is { } expected && fact.Revision != expected)
                throw new ConcurrencyConflictException(FactEntity, fact.Id, currentRevision: fact.Revision);
            return await RetireInAsync(db, fact, reason, now, orgs, c).ConfigureAwait(false) ? 1 : 0;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>The retire inside a write; false when already retired.</summary>
    private async Task<bool> RetireInAsync(MemoryDbContext db, Fact fact, string? reason, DateTimeOffset now,
        IReadOnlyList<OrgView> orgs, CancellationToken c)
    {
        if (fact.ValidTo is not null)
            return false;
        var r = new FactRef(fact.Id);
        var cards = await db.CardFacts.Where(x => x.FactId == fact.Id && !x.IsRemoved).ToListAsync(c)
            .ConfigureAwait(false);
        var cardIds = cards.Select(x => x.CardId).Distinct().ToList();
        await RefuseShadowAsync(db, cardIds, r.ToString(), c).ConfigureAwait(false);
        // a card the generator never writes would never lose the fact in its file
        await RefuseUnwritableAsync(db, cardIds, null, orgs, $"retiring {r}", c).ConfigureAwait(false);
        fact.ValidTo = now;
        fact.RetireReason = string.IsNullOrWhiteSpace(reason) ? "retired" : reason.Trim();
        fact.UpdatedAt = now;
        foreach (var cf in cards)
            cf.IsRemoved = true;
        await _cascade.MarkAsync(db, [fact], now, c).ConfigureAwait(false);
        await db.SaveChangesAsync(c).ConfigureAwait(false);
        return true;
    }

    /// <summary>The query's filters, without cursor, limit and aging.</summary>
    private static async Task<IQueryable<Fact>> FilteredAsync(MemoryDbContext db, FactQuery q, BoundScope scope,
        CancellationToken c)
    {
        var facts = VisibleTo(db, db.Facts, scope);
        if (q.OrgId is { } org)
            facts = facts.Where(f => f.OrgId == org);
        if (q.ProjectId is { } project)
            facts = facts.Where(f => f.ProjectId == project);
        if (q.Type is { } type)
            facts = facts.Where(f => f.Type == type);
        if (!q.IncludeRetired)
            facts = facts.Where(f => f.ValidTo == null);
        if (q.StaleOnly)
            facts = facts.Where(f => f.IsStale);
        if (q.HasCheck)
            facts = facts.Where(f => f.CheckId != null);
        if (q.Kind is { } kind)
            facts = facts.Where(f => f.Kind == kind);
        if (q.Card is { } cardRef)
        {
            var card = await CardAsync(db, cardRef, c).ConfigureAwait(false);
            var ids = db.CardFacts.Where(x => x.CardId == card.Id && !x.IsRemoved).Select(x => x.FactId);
            facts = facts.Where(f => ids.Contains(f.Id));
        }

        return facts;
    }

    /// <summary>A page by id after the cursor; with <paramref name="only"/>, of those facts.</summary>
    private Task<FactPage> PageAsync(FactQuery q, BoundScope scope, IReadOnlyList<long>? only, CancellationToken ct)
    {
        return ReadAsync(async (db, c) =>
        {
            var facts = await FilteredAsync(db, q, scope, c).ConfigureAwait(false);
            if (only is not null)
                facts = facts.Where(f => only.Contains(f.Id));
            var after = facts.Where(f => f.Id > q.AfterId).OrderBy(f => f.Id);
            var page = await after.Take(q.Limit).ToListAsync(c).ConfigureAwait(false);
            var total = await after.CountAsync(c).ConfigureAwait(false);
            var pageIds = page.Select(f => f.Id).ToList();
            var cards = (await (from cf in db.CardFacts
                                join card in db.Cards on cf.CardId equals card.Id
                                where pageIds.Contains(cf.FactId) && !cf.IsRemoved
                                select new { cf.FactId, card.RealPath }).ToListAsync(c).ConfigureAwait(false))
                .ToLookup(x => x.FactId, x => x.RealPath);
            var views = page.Select(f => View(f, [.. cards[f.Id].Distinct().Order(StringComparer.Ordinal)])).ToList();
            return new FactPage(views, Math.Max(0, total - page.Count));
        }, ct);
    }

    /// <summary>The scope rule without liveness: a retired fact is in no card, so it is seen by its project or organisation.</summary>
    private static IQueryable<Fact> VisibleTo(MemoryDbContext db, IQueryable<Fact> facts, BoundScope s)
    {
        var (orgs, personal, work) = (s.Orgs, s.Personal, s.WorkProject);
        if (s.ProjectId is not { } pid)
            return facts.Where(f => orgs.Contains(f.OrgId));
        var org = s.ProjectOrg;
        var inCard = db.CardFacts.Where(cf => !cf.IsRemoved);
        var shown = from cf in inCard
                    join v in db.CardVisibilities on cf.CardId equals v.CardId
                    join d in db.Directories on v.DirectoryId equals d.Id
                    where !v.IsRemoved && (d.ProjectId == pid || (d.ProjectId == null && d.OrgId == org))
                    select cf.FactId;
        var ownersCards = from cf in inCard
                          join k in db.Cards on cf.CardId equals k.Id
                          where (k.Type == FactType.User || k.Type == FactType.Feedback) && personal.Contains(k.OrgId)
                          select cf.FactId;
        return facts.Where(f => f.ProjectId == pid
                                || (f.ProjectId == null && ((f.OrgId == org && !inCard.Any(cf => cf.FactId == f.Id)) ||
                                                            shown.Contains(f.Id)))
                                || (work && personal.Contains(f.OrgId) && ownersCards.Contains(f.Id)));
    }

    private async Task<(IReadOnlyList<FactHit> Hits, long Total)> HitsAsync(bool fullText, Action<SqliteCommand> bind,
        OrgScope scope, CancellationToken ct)
    {
        var bound = await ScopeAsync(scope, ct).ConfigureAwait(false);
        return await ReadAsync<(IReadOnlyList<FactHit>, long)>(async (db, c) =>
        {
            using var cmd = Connection(db).CreateCommand();
            if (fullText)
                cmd.CommandText = SearchSql;
            else
                cmd.CommandText = InScopeSql;
            bind(cmd);
            cmd.Parameters.AddRange(bound.Parameters());
            using var r = await cmd.ExecuteReaderAsync(c).ConfigureAwait(false);
            var hits = new List<FactHit>();
            while (await r.ReadAsync(c).ConfigureAwait(false))
            {
                var id = r.GetInt64(0);
                hits.Add(new FactHit(id, new FactRef(id).ToString(), r.GetString(1), r.GetDouble(2), r.GetInt64(3) != 0,
                    DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(4)), r.GetString(5),
                    DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(6))));
            }

            await r.CloseAsync().ConfigureAwait(false);
            if (!fullText || hits.Count < Convert.ToInt64(cmd.Parameters["$limit"].Value, CultureInfo.InvariantCulture))
                return (hits, hits.Count);
            cmd.CommandText = CountSql;
            return (hits, (long)(await cmd.ExecuteScalarAsync(c).ConfigureAwait(false))!);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Resolves a scope against current organisations and projects; an unknown organisation is not personal.</summary>
    /// <exception cref="NotFoundException">The scope's project or organisation does not exist.</exception>
    private async Task<BoundScope> ScopeAsync(OrgScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var all = await _ubt.OrgsAsync(ct).ConfigureAwait(false);
        return Bind(scope, all, scope.ProjectId is null ? [] : await _ubt.ProjectsAsync(ct).ConfigureAwait(false));
    }

    private static BoundScope Bind(OrgScope scope, IReadOnlyList<OrgView> all, IReadOnlyList<ProjectView> projects)
    {
        var personal = all.Where(o => o.DataClass == DataClass.Personal).Select(o => o.Id).ToList();
        if (scope.ProjectId is { } pid)
        {
            var projectOrg = projects.FirstOrDefault(p => p.Id == pid)?.OrgId
                             ?? throw new NotFoundException($"project {pid} does not exist");
            return new BoundScope(pid, projectOrg, [], personal, !personal.Contains(projectOrg));
        }

        if (scope.OrgId is { } named && all.All(o => o.Id != named))
            throw new NotFoundException($"organisation {named} does not exist");
        // outside a project, personal is read by the site's group rule only; InScope and VisibleTo use it in a work project
        return new BoundScope(null, null,
            scope.Every ? [.. all.Select(o => o.Id)] : scope.OrgId is { } oid ? [oid] : personal, personal, false);
    }

    /// <summary>The given organisation, or the work one a configured term names.</summary>
    private long WorkClass(long orgId, string text, string? why, string? how, IReadOnlyList<OrgView> orgs)
    {
        var name = _workTerms.MatchedOrg(string.Join('\n', text, why ?? "", how ?? ""));
        if (name is null)
            return orgId;
        var term = orgs.Where(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase))
                       .Select(o => (long?)o.Id).FirstOrDefault()
                   ?? throw new RefusedException(
                       $"work term organisation '{name}' does not exist; fix Memory:WorkTerms");
        // a term never makes a fact less strict than it was
        return Strictest(orgId, term, orgs);
    }

    private static string? Field(string? value, string what)
    {
        if (value is null || value.Length == 0)
            return null;
        if (value.Contains('\n', StringComparison.Ordinal) || value.Contains('\r', StringComparison.Ordinal))
            throw new RefusedException($"the {what} is one line");
        return value;
    }

    private static string? Clear(string? value)
    {
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static bool Same(string? a, string? b)
    {
        return string.Equals(a, b, StringComparison.Ordinal);
    }

    /// <summary>One check with the same arguments (or none both): the <c>CheckedAt</c> of one stands for the other.</summary>
    internal static bool SameCheck(string? checkId, string? checkArgs, string? otherId, string? otherArgs)
    {
        return checkId is not null && Same(checkId, otherId) && Same(checkArgs, otherArgs);
    }

    /// <summary>Each id or its live successor, following supersede and merge chains; unknown ids drop out.</summary>
    private static async Task<List<long>> LiveSuccessorsAsync(MemoryDbContext db, List<long> ids, CancellationToken ct)
    {
        var result = new HashSet<long>();
        var pending = ids;
        for (var round = 0; pending.Count > 0 && round < 64; round++)
        {
            var facts = await db.Facts.Where(f => pending.Contains(f.Id)).ToListAsync(ct).ConfigureAwait(false);
            foreach (var f in facts.Where(f => f.ValidTo is null))
                result.Add(f.Id);
            var retired = facts.Where(f => f.ValidTo is not null).Select(f => f.Id).ToList();
            var merged = facts.Where(f => f.MergedIntoId is not null).Select(f => f.MergedIntoId!.Value).ToList();
            var superseding = await db.Facts
                .Where(f => f.SupersedesId != null && retired.Contains(f.SupersedesId.Value)).Select(f => f.Id)
                .ToListAsync(ct).ConfigureAwait(false);
            pending = [.. merged.Concat(superseding).Distinct().Where(id => !result.Contains(id))];
        }

        return [.. result];
    }

    /// <summary>The stricter of two organisations, the first on a tie; unknown counts as work.</summary>
    private static long Strictest(long a, long b, IReadOnlyList<OrgView> orgs)
    {
        var classOf = orgs.ToDictionary(o => o.Id, o => o.DataClass);
        var (ca, cb) = (classOf.GetValueOrDefault(a, DataClass.Work), classOf.GetValueOrDefault(b, DataClass.Work));
        return cb > ca ? b : a;
    }

    private static void ValidText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new RefusedException("fact text is required");
        if (text.Split('\n').Length > MaxLines)
            throw new RefusedException($"a fact is 1-{MaxLines} lines (spec 4.3); split it into several facts");
    }

    private static void ValidKind(string? kind)
    {
        if (kind is not null &&
            (kind.Length is < 2 or > 40 || !kind.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
                                        || kind[0] == '-' || kind[^1] == '-'))
            throw new RefusedException($"fact kind '{kind}' must be lower-kebab, 2-40 characters");
    }

    private void ValidCheck(string? checkId, string? args)
    {
        if (checkId is null)
            return;
        var check = _checks?.Find(checkId) ?? throw new RefusedException($"check '{checkId}' is not registered");
        if (check.Validate(args) is { } why)
            throw new RefusedException($"check '{checkId}': {why}");
    }

    /// <summary>The subagent audience needs a rule trigger.</summary>
    private static void ValidAudience(string? tool, bool subagents)
    {
        if (subagents && tool is null)
            throw new RefusedException(
                "the subagent audience belongs to a rule trigger: give --trigger-tool and --trigger-match too");
    }

    /// <summary>Refuses a rule trigger the push could not run (<see cref="FactTriggers.Invalid"/>).</summary>
    private void ValidTrigger(string? tool, string? match)
    {
        if (FactTriggers.Invalid(tool, match, _triggerLimits.ProbeTimeout) is { } why)
            throw new RefusedException(why);
    }

    /// <summary>Refuses writes to facts in a card of a shadow directory, where the file is the truth; a fact of no card is never refused.</summary>
    private static async Task RefuseShadowAsync(MemoryDbContext db, IReadOnlyCollection<long> cardIds, string what,
        CancellationToken ct)
    {
        if (cardIds.Count == 0)
            return;
        // the one rule (CardOwnership): a card whose file is the truth takes no hub write
        var files = (await CardOwnership.OfAsync(db, cardIds, ct).ConfigureAwait(false))
            .Where(x => x.Value == CardOwner.File).Select(x => x.Key).ToList();
        if (files.Count == 0)
            return;
        var shadow = await (from v in db.CardVisibilities
                            join d in db.Directories on v.DirectoryId equals d.Id
                            join card in db.Cards on v.CardId equals card.Id
                            where files.Contains(v.CardId) && !v.IsRemoved && d.State != DirectoryState.Flipped
                            orderby card.Id, d.Path
                            select new { card.RealPath, d.Path }).FirstAsync(ct).ConfigureAwait(false);
        throw new RefusedException(
            $"{what} is in {shadow.RealPath}, whose directory {shadow.Path} is still in the shadow phase: "
            + "edit the card file; the hub reads it back");
    }

    /// <summary>Refuses a write that would leave a hub card holding text stricter than every directory showing it.</summary>
    /// <remarks>
    /// The generator never writes such a card. A retire or merge (<paramref name="factOrg"/> null) is refused on a card already in that state.
    /// </remarks>
    private static async Task RefuseUnwritableAsync(MemoryDbContext db, IReadOnlyCollection<long> cardIds,
        long? factOrg, IReadOnlyList<OrgView> orgs, string what,
        CancellationToken ct)
    {
        var owned = (await CardOwnership.OfAsync(db, cardIds, ct).ConfigureAwait(false))
            .Where(x => x.Value == CardOwner.Hub).Select(x => x.Key).ToList();
        if (owned.Count == 0)
            return;
        var classOf = orgs.ToDictionary(o => o.Id, o => o.DataClass);

        DataClass Of(long org)
        {
            return classOf.GetValueOrDefault(org, DataClass.Work);
        }

        var shown = (await (from v in db.CardVisibilities
                            where owned.Contains(v.CardId) && !v.IsRemoved
                            join d in db.Directories on v.DirectoryId equals d.Id
                            select new { v.CardId, d.OrgId }).ToListAsync(ct).ConfigureAwait(false))
            .ToLookup(x => x.CardId, x => Of(x.OrgId));
        foreach (var card in await db.Cards.Where(x => owned.Contains(x.Id)).OrderBy(x => x.Id).ToListAsync(ct)
                     .ConfigureAwait(false))
        {
            var widest = shown[card.Id].Max();
            if (card.HeldFromOrgId is not null && Of(card.OrgId) > widest)
                throw new RefusedException(
                    $"{card.RealPath} is classed work until a rescan reads every memory root (one was unread when the card "
                    + $"was first read), and only personal directories show it: the hub cannot write it yet, so {what} is not written; try again after the rescan");
            if (factOrg is null && Of(card.OrgId) > widest)
                throw new RefusedException(
                    $"{card.RealPath} is classed work and only personal directories show it: the hub never writes that "
                    + $"file, so {what} would never reach it; edit the card file instead, the back-flow takes the edit in");
            if (factOrg is { } org && (Of(org) > widest || Of(card.OrgId) > widest))
                throw new RefusedException(
                    $"{what} would put work-class text into {card.RealPath}, which only personal directories show: the hub "
                    + "never writes work text there, so the card would never take it; add it to a card of a work project instead");
        }
    }

    private static async Task<List<long>> CardIdsAsync(MemoryDbContext db, long factId, CancellationToken ct)
    {
        return await db.CardFacts.Where(x => x.FactId == factId && !x.IsRemoved).Select(x => x.CardId).Distinct()
            .ToListAsync(ct).ConfigureAwait(false);
    }

    private static async Task<Fact> FactAsync(MemoryDbContext db, FactRef r, CancellationToken ct)
    {
        return await db.Facts.SingleOrDefaultAsync(f => f.Id == r.Id, ct).ConfigureAwait(false) ??
               throw new NotFoundException($"{r} does not exist");
    }

    /// <summary>By real path, else by slug; an ambiguous slug is refused.</summary>
    private static async Task<Card> CardAsync(MemoryDbContext db, string cardRef, CancellationToken ct)
    {
        var byPath = await db.Cards.FirstOrDefaultAsync(x => x.RealPath == cardRef, ct).ConfigureAwait(false);
        if (byPath is not null)
            return byPath;
        var bySlug = await db.Cards.Where(x => x.Slug == cardRef).Take(2).ToListAsync(ct).ConfigureAwait(false);
        return bySlug switch
        {
            [var one] => one,
            [] => throw new RefusedException($"card '{cardRef}' does not exist"),
            _ => throw new RefusedException($"card slug '{cardRef}' names several cards; give the card's real path")
        };
    }

    private static async Task<FactView> ViewAsync(MemoryDbContext db, Fact f, CancellationToken ct)
    {
        var cards = await (from cf in db.CardFacts
                           join card in db.Cards on cf.CardId equals card.Id
                           where cf.FactId == f.Id && !cf.IsRemoved
                           select card.RealPath).Distinct().ToListAsync(ct).ConfigureAwait(false);
        return View(f, [.. cards.Order(StringComparer.Ordinal)]);
    }

    private static FactView View(Fact f, IReadOnlyList<string> cards)
    {
        return new FactView(f.Id, new FactRef(f.Id).ToString(), f.OrgId, f.ProjectId, f.Type, f.Kind, f.Text, f.Why,
            f.HowToApply,
            f.ValidFrom, f.ValidTo, f.SourceKind, f.SourceRef, f.SupersedesId, f.VerifiedAt, f.CheckId, f.IsStale,
            f.StaleReason, cards,
            f.Revision, f.RetireReason, f.MergedIntoId, f.CheckArgs, f.ExpiresAt)
        {
            TriggerTool = f.TriggerTool, TriggerMatch = f.TriggerMatch, TriggerSubagents = f.TriggerSubagents,
            SourceChanged = f.SourceChanged
        };
    }

    /// <summary>Each term as a quoted FTS5 string, so no user text is read as syntax; control characters separate terms (a NUL ends a string early).</summary>
    private static string FtsQuery(string text)
    {
        return string.Join(' ', new string([.. text.Select(ch => char.IsControl(ch) ? ' ' : ch)])
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(term => "\"" + term.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""));
    }

    private Task<T> WriteAsync<T>(ChangeContext ctx,
        Func<MemoryDbContext, DateTimeOffset, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        return _writer.WriteAsync(ctx, (s, c) => work(s.Db<MemoryDbContext>(), s.Now, c), ct);
    }

    private Task<T> ReadAsync<T>(Func<MemoryDbContext, CancellationToken, Task<T>> read, CancellationToken ct)
    {
        return _reader.ReadAsync(read, ct);
    }

    private static SqliteConnection Connection(MemoryDbContext db)
    {
        return (SqliteConnection)db.Database.GetDbConnection();
    }

    private sealed record BoundScope(
        long? ProjectId,
        long? ProjectOrg,
        List<long> Orgs,
        List<long> Personal,
        bool WorkProject)
    {
        public SqliteParameter[] Parameters()
        {
            return
            [
                new("$projectId", ProjectId is { } project ? project : DBNull.Value),
                new("$projectOrg", ProjectOrg is { } org ? org : DBNull.Value),
                new("$orgs", JsonSerializer.Serialize(Orgs)), new("$personal", JsonSerializer.Serialize(Personal)),
                new("$workProject", WorkProject ? 1 : 0)
            ];
        }
    }
}