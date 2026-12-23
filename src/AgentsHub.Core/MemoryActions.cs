using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Search;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Core;

/// <summary>
///     The fact and directory orchestration shared by the pipe and the site: after a fact write its graph node,
///     citations and flipped cards' files follow. Owner-only writes check their <see cref="OwnerProof" /> here, so no
///     caller can skip it. Built only with <c>Memory:Enabled</c>.
/// </summary>
/// <remarks>
///     <c>from</c> is the project a request speaks from; it carries the refusal of writing personal data from a work
///     project.
/// </remarks>
public sealed partial class MemoryActions(
    IUbtService ubt,
    MemoryConfig config,
    HubReader reader,
    ILogger<MemoryActions> log,
    OwnerRule owner,
    IMemoryService memory,
    IMemoryDirectories directories,
    IMemoryImporter importer,
    IFactChecks checks,
    IBackFlow backFlow,
    TimeProvider time,
    IGraphService? graph = null,
    NearDuplicates? nearDuplicates = null,
    IReadOnlyList<IGraphParser>? citations = null)
{
    /// <summary>
    ///     The keyed service that replaces <see cref="MemoryRegistrations.CitationParsers" /> for a fact's citations; none
    ///     is registered outside tests.
    /// </summary>
    public const string CitationsKey = "memory-actions-citations";

    private const string OwnerAgent = "owner";

    /// <summary>The origin of a fact's citations by parser <c>x</c>, the import's: <c>parser:fact-x</c>.</summary>
    private const string FactOriginPrefix = "parser:fact-";

    private const string MergeDoes = "merges facts (D96)",
        MergeCommand = "aghub memory merge <F> <F> --write",
        MergeSiteDoes = "merge facts";

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly IReadOnlyList<IGraphParser> _citations = citations ?? MemoryRegistrations.CitationParsers();

    public Task<FactView> AddFactAsync(NewFact f, ProjectView? from, ChangeContext ctx, CancellationToken ct)
    {
        return AddFactCoreAsync(f, false, from, ctx, ct);
    }

    private async Task<FactView> AddFactCoreAsync(NewFact f, bool refuseTwin, ProjectView? from, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f.Card is { } card)
            await RefuseAddFromWorkAsync(from, card, await CardOrgAsync(card, ct).ConfigureAwait(false), ct)
                .ConfigureAwait(false);
        var added = await memory.AddFactAsync(f, refuseTwin, ctx, ct).ConfigureAwait(false);
        await WriteFactGraphAsync(added, ctx, ct).ConfigureAwait(false);
        await WriteCardsAsync(added.Cards, ctx, ct).ConfigureAwait(false);
        return added;
    }

    /// <summary>
    ///     <c>aghub fact add</c>: unless <paramref name="force" />, a fact that repeats or nearly repeats a live fact of its
    ///     organisation is refused. The near check fails open (<see cref="AddedFact.NearCheckNotRun" />), a retried add is not
    ///     checked, the exact check repeats inside the write, and a <paramref name="replayed" /> add meets it alone.
    /// </summary>
    public async Task<AddedFact> AddFactAsync(NewFact f, bool force, bool replayed, ProjectView? from,
        ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(f);
        string? notRun = null;
        // a retry of an applied add returns the first result: it is no duplicate of itself
        var checkTwin = !force && !(ctx.IdempotencyKey is { } key &&
                                    await reader.HasIdempotencyKeyAsync(key, ct).ConfigureAwait(false));
        if (checkTwin)
        {
            if (f.Card is { } card)
                await RefuseAddFromWorkAsync(from, card, await CardOrgAsync(card, ct).ConfigureAwait(false), ct)
                    .ConfigureAwait(false);
            var target = await memory.AddTargetAsync(f, ct).ConfigureAwait(false);
            if (target.Twin is { } twin)
                throw await DuplicateAsync(twin, "duplicate", "", ct).ConfigureAwait(false);
            if (!replayed)
            {
                var near = nearDuplicates is null
                    ? new NearCheck(null, "search is not enabled on this hub (Search:Enabled)")
                    : await nearDuplicates.FindAsync(target.OrgId, f, ct).ConfigureAwait(false);
                if (near.Duplicate is { } dup)
                    throw await DuplicateAsync(dup.FactId, "near-duplicate",
                            string.Create(CultureInfo.InvariantCulture, $" (cosine {dup.Cosine:0.00})"), ct)
                        .ConfigureAwait(false);
                notRun = near.NotRun;
            }
        }

        return new AddedFact(await AddFactCoreAsync(f, checkTwin, from, ctx, ct).ConfigureAwait(false), notRun);
    }

    private async Task<RefusedException> DuplicateAsync(long factId, string what, string detail, CancellationToken ct)
    {
        var fact = await memory.GetFactAsync(new FactRef(factId), ct).ConfigureAwait(false);
        return new RefusedException(
            $"{what} of {fact.DisplayId}{detail}: update it with aghub fact update {fact.DisplayId} --rev {fact.Revision}, or add with --force");
    }

    /// <summary>
    ///     A new wording is a new fact: its node and citations are written, the superseded one's citations end; the cards are
    ///     written either way.
    /// </summary>
    public async Task<FactView> UpdateFactAsync(FactRef r, FactPatch p, long revision, ProjectView? from,
        ChangeContext ctx, CancellationToken ct)
    {
        await RefuseFromWorkAsync(from, r, ct).ConfigureAwait(false);
        var updated = await memory.UpdateFactAsync(r, p, revision, ctx, ct).ConfigureAwait(false);
        if (updated.Id != r.Id)
        {
            await ClearFactCitationsAsync(r, updated.OrgId, ctx, ct).ConfigureAwait(false);
            await WriteFactGraphAsync(updated, ctx, ct).ConfigureAwait(false);
        }

        await WriteCardsAsync(updated.Cards, ctx, ct).ConfigureAwait(false);
        return updated;
    }

    /// <summary>
    ///     Retires the fact (with the revision the caller read, when given), ends its citations and writes the cards it
    ///     was in.
    /// </summary>
    /// <returns>The cards the fact left (real paths).</returns>
    public async Task<IReadOnlyList<string>> RetireFactAsync(FactRef r, string? reason, long? revision,
        ProjectView? from, ChangeContext ctx, CancellationToken ct)
    {
        await RefuseFromWorkAsync(from, r, ct).ConfigureAwait(false);
        var before = await memory.GetFactAsync(r, ct).ConfigureAwait(false);
        if (revision is { } expected)
            await memory.RetireFactAsync(r, reason, expected, ctx, ct).ConfigureAwait(false);
        else
            await memory.RetireFactAsync(r, reason, ctx, ct).ConfigureAwait(false);
        await ClearFactCitationsAsync(r, before.OrgId, ctx, ct).ConfigureAwait(false);
        await WriteCardsAsync(before.Cards, ctx, ct).ConfigureAwait(false);
        return before.Cards;
    }

    /// <summary>
    ///     Someone looked at the fact itself: the stale mark cleared, <c>VerifiedAt</c> now. No text changes, so no card
    ///     is written.
    /// </summary>
    public Task MarkVerifiedAsync(FactRef r, ChangeContext ctx, CancellationToken ct)
    {
        return memory.MarkVerifiedAsync(r.Id, time.GetUtcNow(), ctx, ct);
    }

    /// <summary>Runs the fact's registered check now (<see cref="IFactChecks.RunCheckAsync" />).</summary>
    public Task<CheckOutcome> RunCheckAsync(FactRef r, ChangeContext ctx, CancellationToken ct)
    {
        return checks.RunCheckAsync(r, ctx, ct);
    }

    /// <summary>
    ///     Owner only, no fresh passkey: closes a back-flow conflict (D149). A database edit taken over a file's fact is a new
    ///     wording; a fact retired again ends its citations.
    /// </summary>
    /// <returns>The fact that stands, if any, and the card files the generator left, each with its reason.</returns>
    public async Task<(FactView? Fact, IReadOnlyList<SkippedWrite> NotWritten)> ResolveConflictAsync(OwnerProof proof,
        long id, ConflictChoice choice,
        long revision, ChangeContext ctx, CancellationToken ct)
    {
        owner.RequireOwner(proof, "resolves a memory conflict", "the site's conflict choice");
        var conflict = await reader.ReadAsync<MemoryDbContext, (long OrgId, long? FileFactId, string? Card)?>(
            async (db, c) =>
                await db.Conflicts.Where(x => x.Id == id)
                    .Select(x => new
                    {
                        x.OrgId, x.FileFactId,
                        Card = db.Cards.Where(k => k.Id == x.CardId).Select(k => k.RealPath).FirstOrDefault()
                    })
                    .FirstOrDefaultAsync(c).ConfigureAwait(false) is { } row
                    ? (row.OrgId, row.FileFactId, row.Card)
                    : null, ct).ConfigureAwait(false);
        var fact = await memory.ResolveConflictAsync(id, choice, revision, ctx, ct).ConfigureAwait(false);
        IReadOnlyList<string> cards = [];
        if (fact is not null && conflict?.FileFactId is { } fileId && fact.Id != fileId)
        {
            await ClearFactCitationsAsync(new FactRef(fileId), fact.OrgId, ctx, ct).ConfigureAwait(false);
            await WriteFactGraphAsync(fact, ctx, ct).ConfigureAwait(false);
            cards = fact.Cards;
        }
        else if (choice == ConflictChoice.RetireAgain && conflict is { FileFactId: { } retired } row)
        {
            await ClearFactCitationsAsync(new FactRef(retired), row.OrgId, ctx, ct).ConfigureAwait(false);
            cards = row.Card is { } card ? [card] : [];
        }

        return (fact, await WriteCardsAsync(cards, ctx, ct).ConfigureAwait(false));
    }

    /// <summary>Owner only, no fresh passkey: the pair is recorded as kept apart.</summary>
    public async Task DismissSimilarAsync(OwnerProof proof, FactRef a, FactRef b, ChangeContext ctx,
        CancellationToken ct)
    {
        owner.RequireOwner(proof, "keeps similar facts apart", "the site's import review");
        await memory.DismissSimilarAsync(a, b, ctx, ct).ConfigureAwait(false);
    }

    /// <summary>
    ///     Owner only, a dry run too: it holds the writer for its whole length. A step-up grant names one directory, so a site
    ///     import names exactly one root.
    /// </summary>
    /// <param name="roots">Configured roots by full path; empty = every one (the pipe only).</param>
    /// <param name="batch">Called once per committed batch.</param>
    public async Task<MemoryImportReport> ImportAsync(OwnerProof proof, IReadOnlyCollection<string> roots, bool dryRun,
        ChangeContext ctx, CancellationToken ct,
        Action? batch = null)
    {
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(roots);
        var subject = proof is OwnerProof.Pipe ? "" : roots.Count == 1 ? DirectoryKey(roots.First()) : "";
        owner.Require(proof, OwnerActions.ImportDirectory, subject, "imports the memory", "aghub memory import",
            "import a memory directory");
        if (proof is not OwnerProof.Pipe && roots.Count != 1)
            throw new RefusedException("an import from the site names one directory");
        var options = new MemoryImportOptions(Roots(roots), dryRun)
        {
            // a root left out by --root is unread, never unconfigured: classification uses every root
            Configured = config.Roots,
            Progress = (p, _) =>
            {
                batch?.Invoke();
                LogImportProgress(log, p.RootNumber, p.Roots, p.Root, p.CardsDone, p.Cards, p.RootDone);
                return Task.CompletedTask;
            }
        };
        return await importer.ImportAsync(options, ctx, ct).ConfigureAwait(false);
    }

    /// <summary>Owner only (D96): the context's agent is the owner, never the request's. The older of the two ids is kept.</summary>
    public async Task<FactView> MergeAsync(OwnerProof proof, FactRef a, FactRef b, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        owner.Require(proof, OwnerActions.MergeFacts, MergeSubject(a, b), MergeDoes, MergeCommand, MergeSiteDoes);
        var (keep, drop) = a.Id <= b.Id ? (a, b) : (b, a);
        ctx = ctx with { Agent = OwnerAgent };
        await memory.MergeFactsAsync(keep, drop, ctx, ct).ConfigureAwait(false);
        var kept = await memory.GetFactAsync(keep, ct).ConfigureAwait(false);
        await ClearFactCitationsAsync(drop, kept.OrgId, ctx, ct).ConfigureAwait(false);
        return kept;
    }

    /// <summary>The merge proof checked, not used up: without it the site says nothing of the pair, and a refused pair keeps the grant.</summary>
    public void CheckMergeProof(OwnerProof proof, FactRef a, FactRef b)
    {
        owner.Check(proof, OwnerActions.MergeFacts, MergeSubject(a, b), MergeDoes, MergeCommand, MergeSiteDoes);
    }

    /// <summary>Owner only (D92, D126): flips one directory. The proof is checked before anything of the directory is read.</summary>
    /// <param name="directory">The directory's path: the pipe's argument, or the stored path the site resolved its key to.</param>
    public async Task<DirectoryView> SwitchAsync(OwnerProof proof, string directory, ChangeContext ctx,
        Action<FlipStep>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(directory);
        owner.Require(proof, OwnerActions.SwitchDirectory, Subject(proof, directory), "flips a memory directory",
            "aghub memory flip --dir <path> --write",
            "switch a memory directory");
        return await directories.FlipAsync(Dir(directory), ctx, ct, progress).ConfigureAwait(false);
    }

    /// <summary>Owner only (<see cref="OwnerActions.SwitchBackDirectory" />): back to the shadow phase; no file is touched.</summary>
    public async Task<DirectoryView> SwitchBackAsync(OwnerProof proof, string directory, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(directory);
        owner.Require(proof, OwnerActions.SwitchBackDirectory, Subject(proof, directory), "unflips a memory directory",
            "aghub memory unflip --dir <path> --write",
            "switch a memory directory back");
        return await directories.UnflipAsync(Dir(directory), ctx, ct).ConfigureAwait(false);
    }

    /// <summary>The back-flow over one card file now, even when the hub read this content already (<c>force</c>).</summary>
    public Task<BackFlowResult> ReadCardFileAsync(string realPath, ChangeContext ctx, CancellationToken ct)
    {
        return backFlow.FileChangedAsync(realPath, ctx, ct, true);
    }

    /// <summary>
    ///     The grant subject of a directory: full path without trailing separator, lower-cased on Windows. Never a path to act
    ///     on (<see cref="StoredPathAsync" />).
    /// </summary>
    [SuppressMessage("Globalization", "CA1308",
        Justification = "the subject key is lower-case on purpose: one key for every case alias")]
    public static string DirectoryKey(string path)
    {
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return OperatingSystem.IsWindows() ? key.ToLowerInvariant() : key;
    }

    /// <summary>The subject of a merge: <c>F-&lt;older&gt;+F-&lt;newer&gt;</c>, the same whichever order the two come in.</summary>
    public static string MergeSubject(FactRef a, FactRef b)
    {
        var (older, newer) = a.Id <= b.Id ? (a, b) : (b, a);
        return $"{older}+{newer}";
    }

    /// <summary>
    ///     The stored or configured path for <paramref name="key" />, or null. Compared in memory: the store's
    ///     case-insensitive match folds ASCII only.
    /// </summary>
    public async Task<string?> StoredPathAsync(string key, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(key);
        foreach (var d in await directories.ListAsync(ct).ConfigureAwait(false))
            if (string.Equals(DirectoryKey(d.Path), key, StringComparison.Ordinal))
                return d.Path;
        return config.Roots.FirstOrDefault(r => string.Equals(DirectoryKey(r.Path), key, StringComparison.Ordinal))
            ?.Path;
    }

    /// <summary>
    ///     Empty for a pipe proof, which takes no grant, so a non-owner meets the owner refusal before the path is read.
    /// </summary>
    private static string Subject(OwnerProof proof, string directory)
    {
        return proof is OwnerProof.Pipe || directory.Length == 0 ? "" : DirectoryKey(directory);
    }

    private static string Dir(string directory)
    {
        return directory.Length > 0 ? directory : throw new RefusedException("name the directory: --dir <path>");
    }

    /// <summary>
    ///     The organisation of the card a request names: by real path, else by slug (the store's own rule, so both name
    ///     one card).
    /// </summary>
    public Task<long> CardOrgAsync(string cardRef, CancellationToken ct)
    {
        return reader.ReadAsync<MemoryDbContext, long>(async (db, c) =>
        {
            if (await db.Cards.Where(x => x.RealPath == cardRef).Select(x => (long?)x.OrgId).FirstOrDefaultAsync(c)
                    .ConfigureAwait(false) is { } byPath)
                return byPath;
            var bySlug = await db.Cards.Where(x => x.Slug == cardRef).Select(x => x.OrgId).Take(2).ToListAsync(c)
                .ConfigureAwait(false);
            return bySlug switch
            {
                [var one] => one,
                [] => throw new RefusedException($"card '{cardRef}' does not exist"),
                _ => throw new RefusedException(
                    $"card slug '{cardRef}' names several cards; give the card's real path")
            };
        }, ct);
    }

    /// <summary>
    ///     Writes the flipped cards' files after a fact change; a file the generator leaves is logged, returned and retried by
    ///     the next back-flow pass.
    /// </summary>
    private async Task<IReadOnlyList<SkippedWrite>> WriteCardsAsync(IReadOnlyList<string> cards, ChangeContext ctx,
        CancellationToken ct)
    {
        if (cards.Count == 0)
            return [];
        var skipped = await directories.WriteCardsAsync(cards, ctx, ct).ConfigureAwait(false);
        foreach (var s in skipped)
            LogCardNotWritten(log, s.Path, s.Reason);
        return skipped;
    }

    private static NodeRef FactNode(long factId)
    {
        return new NodeRef(NodeKinds.Fact, new FactRef(factId).ToString());
    }

    private static string Label(string text)
    {
        return text.Length <= 80 ? text.Split('\n')[0] : text[..77].Split('\n')[0] + "...";
    }

    /// <summary>
    ///     The graph side of a fact added or reworded: its node and, for a fact of no card, its citations under the import's
    ///     origin. Idempotent, with no idempotency key (the fact's write holds it). A <c>[[slug]]</c> resolves only among
    ///     cards every scope reading the fact sees (architecture 8.1, V2).
    /// </summary>
    private async Task WriteFactGraphAsync(FactView fact, ChangeContext ctx, CancellationToken ct)
    {
        if (graph is null)
            return;
        ctx = ctx with { IdempotencyKey = null };
        var node = FactNode(fact.Id);
        await graph.UpsertNodesAsync(fact.OrgId, [new NodeDraft(node, Label(fact.Text))], ctx, ct)
            .ConfigureAwait(false);
        if (fact.Cards.Count > 0)
            return;
        var projects = await ubt.ProjectsAsync(ct).ConfigureAwait(false);
        var keys = projects.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        // the repository commits and repo-relative paths are looked up in: the one configured for the fact's project, when there is one
        var projectKey = fact.ProjectId is { } pid ? projects.FirstOrDefault(p => p.Id == pid)?.Key : null;
        var repo = projectKey is null
            ? null
            : config.Roots.FirstOrDefault(r =>
                    r.RepoPath is not null &&
                    string.Equals(r.ProjectKey, projectKey, StringComparison.OrdinalIgnoreCase))
                ?.RepoPath;
        foreach (var parser in _citations)
        {
            var (edges, drafts) = (new List<EdgeDraft>(), new List<NodeDraft>());
            foreach (var text in new[] { fact.Text, fact.Why, fact.HowToApply }.OfType<string>())
            {
                ParseResult found;
                try
                {
                    found = parser.Parse(new ParseInput(node.ToString(), text, fact.OrgId, keys, repo, node));
                }
                catch (RegexMatchTimeoutException)
                {
                    // the fact stays saved and its other writes go on; only this text's citations by this parser are left out
                    LogCitationsOutOfTime(log, fact.Id, parser.Name);
                    continue;
                }

                if (parser is CardLinkParser)
                {
                    // a [[slug]] cites the one card of that slug; none or several stay unresolved (D94)
                    foreach (var edge in found.Edges)
                    {
                        var target = await CardNodeAsync(edge.To.Key, fact, ct).ConfigureAwait(false);
                        edges.Add(edge with
                        {
                            Kind = EdgeKinds.Cites,
                            To = target ?? new NodeRef(NodeKinds.CardRef, edge.To.Key)
                        });
                        if (target is null)
                            drafts.Add(new NodeDraft(new NodeRef(NodeKinds.CardRef, edge.To.Key), edge.To.Key, true));
                    }

                    continue;
                }

                edges.AddRange(found.Edges.Select(x => x with { Kind = EdgeKinds.Cites }));
                drafts.AddRange(found.Nodes);
            }

            await graph.ReplaceEdgesAsync(fact.OrgId, FactOriginPrefix + parser.Name, node.ToString(), edges, ctx, ct,
                drafts).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     The one live card with this slug that every scope reading <paramref name="fact" /> sees; null for none or several.
    ///     Unseen cards neither resolve the link nor make it ambiguous.
    /// </summary>
    private async Task<NodeRef?> CardNodeAsync(string slug, FactView fact, CancellationToken ct)
    {
        var org = fact.OrgId;
        var named = await reader.ReadAsync<MemoryDbContext, List<(long Id, string RealPath, bool AllProjects)>>(
                async (db, c) =>
                    (await db.Cards.Where(x => x.Slug == slug && !x.IsArchived).Select(x => new
                    {
                        x.Id, x.RealPath,
                        AllProjects = db.CardVisibilities.Any(v => v.CardId == x.Id && !v.IsRemoved
                                          && db.Directories.Any(d =>
                                              d.Id == v.DirectoryId && d.ProjectId == null && d.OrgId == org))
                                      && !db.CardFacts.Any(cf =>
                                          cf.CardId == x.Id && !cf.IsRemoved &&
                                          db.Facts.Any(f => f.Id == cf.FactId && f.ProjectId != null))
                    }).ToListAsync(c).ConfigureAwait(false)).Select(x => (x.Id, x.RealPath, x.AllProjects)).ToList(),
                ct)
            .ConfigureAwait(false);
        if (named.Count == 0)
            return null;
        List<long> ids = [.. named.Select(x => x.Id)];
        var seen = (await memory.SiteCardsAsync(ids, OrgScope.Organisation(org), ct).ConfigureAwait(false)).ToHashSet();
        if (fact.ProjectId is { } pid)
            seen.IntersectWith(await memory.SiteCardsAsync(ids, OrgScope.Project(pid), ct).ConfigureAwait(false));
        else
            seen.IntersectWith(named.Where(x => x.AllProjects).Select(x => x.Id));
        return named.Where(x => seen.Contains(x.Id)).ToList() is [var one]
            ? MemoryImporter.CardNode(one.RealPath)
            : null;
    }

    /// <summary>
    ///     Ends the citations written under a fact's own slot (<see cref="WriteFactGraphAsync" />) once the fact is retired,
    ///     superseded or merged away; its node stays, as every node does.
    /// </summary>
    private async Task ClearFactCitationsAsync(FactRef fact, long orgId, ChangeContext ctx, CancellationToken ct)
    {
        if (graph is null)
            return;
        ctx = ctx with { IdempotencyKey = null };
        var slot = FactNode(fact.Id).ToString();
        foreach (var parser in _citations)
            await graph.ReplaceEdgesAsync(orgId, FactOriginPrefix + parser.Name, slot, [], ctx, ct)
                .ConfigureAwait(false);
    }

    /// <summary>
    ///     A <c>fact:F-n</c> node that names an existing fact and is not in the graph yet is written; anything else is left to
    ///     the
    ///     graph's own answer.
    /// </summary>
    public async Task EnsureFactNodeAsync(NodeRef node, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        // a key that is no fact id is left alone: the graph says the node does not exist
        if (graph is null || node.Kind != NodeKinds.Fact || !FactRef.TryParse(node.Key, out var fact)
            || await graph.NodeAsync(node, ct).ConfigureAwait(false) is not null)
            return;
        var view = await memory.GetFactAsync(fact, ct).ConfigureAwait(false);
        await graph.UpsertNodesAsync(view.OrgId, [new NodeDraft(FactNode(view.Id), Label(view.Text))],
            ctx with { IdempotencyKey = null }, ct).ConfigureAwait(false);
    }

    /// <summary>The configured roots, or those of them <paramref name="listed" /> names (by full path).</summary>
    public IReadOnlyList<MemoryRoot> Roots(IReadOnlyCollection<string> listed)
    {
        ArgumentNullException.ThrowIfNull(listed);
        if (config.Roots.Count == 0)
            throw new RefusedException("no memory roots are configured: add Memory:Roots to the machine config (D55)");
        if (listed.Count == 0)
            return config.Roots;
        var roots = new List<MemoryRoot>();
        foreach (var text in listed)
        {
            var path = Path.IsPathFullyQualified(text)
                ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(text))
                : text;
            roots.Add(config.Roots.FirstOrDefault(c => PathComparer.Equals(c.Path, path))
                      ?? throw new RefusedException(
                          $"{text} is not a configured memory root; configured: {string.Join(", ", config.Roots.Select(c => c.Path))}"));
        }

        return [.. roots.Distinct()];
    }

    /// <summary>A fact added from a work project to a personal card would store work content as personal: refused.</summary>
    private async Task RefuseAddFromWorkAsync(ProjectView? from, string card, long cardOrg, CancellationToken ct)
    {
        if (from is not { } project)
            return;
        var classes = (await ubt.OrgsAsync(ct).ConfigureAwait(false)).ToDictionary(o => o.Id, o => o.DataClass);
        if (classes.GetValueOrDefault(project.OrgId, DataClass.Work) == DataClass.Work &&
            classes.GetValueOrDefault(cardOrg, DataClass.Work) == DataClass.Personal)
            throw new RefusedException(
                $"card {card} is a personal card and {project.Key} is a work project: it is read-only here; add the fact from a personal project");
    }

    /// <summary>A work project shows personal facts to be read, never changed.</summary>
    private async Task RefuseFromWorkAsync(ProjectView? from, FactRef fact, CancellationToken ct)
    {
        if (from is not { } project)
            return;
        var classes = (await ubt.OrgsAsync(ct).ConfigureAwait(false)).ToDictionary(o => o.Id, o => o.DataClass);
        if (classes.GetValueOrDefault(project.OrgId, DataClass.Work) != DataClass.Work)
            return;
        var view = await memory.GetFactAsync(fact, ct).ConfigureAwait(false);
        if (classes.GetValueOrDefault(view.OrgId, DataClass.Work) == DataClass.Personal)
            throw new RefusedException(
                $"{fact} is a personal fact and {project.Key} is a work project: it is read-only here; change it from a personal project");
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "fact {FactId}: the {Parser} citation search ran out of time; its citations are left out")]
    static partial void LogCitationsOutOfTime(ILogger logger, long factId, string parser);

    [LoggerMessage(Level = LogLevel.Warning, Message = "memory card {Card} not written: {Reason}")]
    static partial void LogCardNotWritten(ILogger logger, string card, string reason);

    [LoggerMessage(Level = LogLevel.Information,
        Message =
            "memory import: root {Number} of {Roots} {Root}: {Done} of {Cards} card files, root done: {RootDone}")]
    static partial void LogImportProgress(ILogger log, int number, int roots, string root, int done, int cards,
        bool rootDone);
}

/// <summary>
///     A fact <c>aghub fact add</c> added, and why the near-duplicate check did not run (null = it ran, or the add
///     was forced).
/// </summary>
public sealed record AddedFact(FactView Fact, string? NearCheckNotRun);