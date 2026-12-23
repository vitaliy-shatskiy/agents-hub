using System.Globalization;
using AgentsHub.Atlas;
using AgentsHub.Core.Embedding;
using AgentsHub.Core.Graphql;
using AgentsHub.Core.Queue;
using AgentsHub.Graph;
using AgentsHub.Memory;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Push;
using AgentsHub.Search;
using AgentsHub.Site;
using AgentsHub.Site.Domain;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Grpc.Core;
using Wire = AgentsHub.Contracts;

namespace AgentsHub.Core;

/// <summary>
///     The <c>HubMemory</c> service: facts, memory import, similar report and merge, push, graph and find. Module
///     exceptions become status codes in <see cref="ErrorMapping" />. A switched-off module
///     (<see cref="HubFeatures" />) answers <c>Unimplemented</c> "... is not enabled on this hub".
/// </summary>
/// <remarks>
///     Everything arriving here is untrusted agent input: the envelope fills provenance, never authority. Writes run
///     <see cref="MemoryActions" />, the code the site runs. Owner-only rpcs build an <see cref="OwnerProof.Pipe" /> and
///     nothing else.
/// </remarks>
public sealed partial class MemoryGrpcService(
    IUbtService ubt,
    OwnerRule owner,
    MemoryConfig config,
    IServiceProvider services,
    IMemoryService? memory = null,
    IMemoryImporter? importer = null,
    IGraphService? graph = null,
    IHybridSearch? search = null,
    SimilarFacts? similar = null,
    IFactPush? push = null,
    IMemoryDirectories? directories = null,
    IBackFlow? backFlow = null,
    IAtlasService? atlas = null,
    AtlasPushService? atlasPush = null,
    ISiteService? site = null,
    SiteOptions? siteOptions = null,
    MemoryActions? actions = null,
    AtlasRefreshRequests? refreshes = null,
    EmbeddingPrewarm? prewarm = null,
    FactUsageRecorder? usage = null)
    : Wire.HubMemory.HubMemoryBase
{
    private const string OwnerAgent = "owner";

    /// <summary>
    ///     A fact hit's title in <c>find</c>: its first line, cut (D58's budget; the snippet shows where the query
    ///     matched).
    /// </summary>
    internal const int MaxTitle = 120;

    private const int MaxGraphLimit = 200;

    /// <summary>The longest part of a brief that find ranks facts by (as much as the prompt hook reads).</summary>
    private const int MaxBriefChars = 4000;

    /// <summary>The default and the cap of a read-only sign-in link's minutes.</summary>
    internal const int SigninLinkMinutes = 120, SigninLinkMaxMinutes = SigninLink.MaxMinutes;

    /// <summary>The classes <c>aghub pack --class</c> takes; <c>public</c> matches no fact yet.</summary>
    private static readonly string[] PackClasses = ["personal", "work", "public"];

    /// <summary>Time a pack needs after the brief's vector: the rest of find, the pusher and the reply (about 100 ms measured).</summary>
    private static readonly TimeSpan PackReserve = TimeSpan.FromMilliseconds(300);

    /// <summary>How long an enrolment link is live (D106, D123).</summary>
    internal static readonly TimeSpan EnrollLifetime = TimeSpan.FromMinutes(10);

    /// <summary>
    ///     The site's view ids in <see cref="Graphql.AtlasViewId" /> order (web/packages/core atlas/views.ts
    ///     <c>atlasViewIds</c>).
    /// </summary>
    internal static readonly string[] AtlasViewNames =
        ["landscape", "project", "dynamic", "deployment", "data-model", "matrix", "decisions", "hooks"];

    private static readonly string[] TypeNames = ["user", "feedback", "project", "reference"];

    /// <summary>Where a graph or Atlas read asks what the scope sees of memory. Required: without it only organisations would filter.</summary>
    private readonly IServiceProvider _services = services ?? throw new ArgumentNullException(nameof(services));

    private IMemoryService Facts => memory ?? throw Off("memory", "Memory:Enabled");

    private MemoryActions Actions => actions ?? throw Off("memory", "Memory:Enabled");

    private IMemoryImporter Importer => importer ?? throw Off("memory", "Memory:Enabled");

    private IFactPush Pusher => push ?? throw Off("memory", "Memory:Enabled");

    private IMemoryDirectories Directories => directories ?? throw Off("memory", "Memory:Enabled");

    private IBackFlow BackFlow => backFlow ?? throw Off("memory", "Memory:Enabled");

    private IGraphService Graph => graph ?? throw Off("graph", "Graph:Enabled");

    private IHybridSearch Search => search ?? throw Off("search", "Search:Enabled");

    private TimeProvider Time => _services.GetService<TimeProvider>() ?? TimeProvider.System;

    /// <summary>What a rpc of a module that is switched off answers: the CLI prints the message and exits 2 (could not run).</summary>
    private static RpcException Off(string feature, string key)
    {
        return new RpcException(new Status(StatusCode.Unimplemented,
            $"{feature} is not enabled on this hub: set {key} to true in the machine config and restart the hub"));
    }

    public override async Task<Wire.FactReply> FactAdd(Wire.FactAddRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var act = Actions;
        var type = ParseType(r.Type) ??
                   throw new RefusedException($"a fact needs a type: {string.Join(", ", TypeNames)}");
        if (IsStanding(r.Kind))
            OwnerOnly(call, "flags a fact standing",
                $"aghub fact add --type {r.Type} --text <text> --kind {FactKinds.Standing}");
        // a rule trigger is the owner's, as a standing fact is
        if (r.TriggerTool.Length > 0 || r.TriggerMatch.Length > 0 || r.TriggerSubagents)
            OwnerOnly(call, "sets a rule trigger",
                $"aghub fact add --type {r.Type} --text <text> --trigger-tool <tools> --trigger-match <regex>");
        var card = Known(r.Card);
        var given = r.ProjectKey.Length > 0 ? await ProjectByKeyAsync(r.ProjectKey, ct).ConfigureAwait(false) : null;
        long orgId;
        long? projectId = null;
        if (card is null)
        {
            // a fact of no card belongs to the project: the one named, else the cwd's
            var project = given ?? await ProjectAsync(r.Envelope, "", ct).ConfigureAwait(false) ??
                throw NoProject(r.Envelope);
            (orgId, projectId) = (project.OrgId, project.Id);
        }
        else
        {
            // a fact of a card is that card's organisation's data (D100), whatever directory the call came from; a project named
            // beside it can only make it stricter
            var cardOrg = await act.CardOrgAsync(card, ct).ConfigureAwait(false);
            orgId = given is null ? cardOrg : await StricterAsync(cardOrg, given.OrgId, ct).ConfigureAwait(false);
        }

        var ctx = HubGrpcService.Context(r.Envelope);
        var fact = new NewFact(orgId, projectId, type, r.Text, Known(r.Why), Known(r.HowToApply), Known(r.Kind), card,
            Known(r.CheckId), Known(r.CheckArgs),
            r.ExpiresAt == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(r.ExpiresAt))
        {
            TriggerTool = Known(r.TriggerTool), TriggerMatch = Known(r.TriggerMatch),
            TriggerSubagents = r.TriggerSubagents
        };
        // the cwd's project carries the refusal of a personal card written from a work project (a fact of no card has no card to refuse)
        var from = card is null ? null : await ProjectAsync(r.Envelope, "", ct).ConfigureAwait(false);
        // the answer's scope is read before the write: a scope read that fails fails the call with nothing written
        var answer = await AnswerAsync(r.Envelope, r.ProjectKey, "", ct).ConfigureAwait(false);
        // a line of the offline queue, replayed with nobody to answer, meets the exact check only
        var added = await act.AddFactAsync(fact, r.Force, call is ReplayCallContext { FromQueue: true }, from, ctx, ct)
            .ConfigureAwait(false);
        return new Wire.FactReply { Fact = answer.Of(added.Fact), NearCheckNotRun = added.NearCheckNotRun ?? "" };
    }

    public override async Task<Wire.FactReply> FactUpdate(Wire.FactUpdateRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var facts = Facts;
        var patch = new FactPatch(r.HasText ? r.Text : null, r.HasWhy ? r.Why : null,
            r.HasHowToApply ? r.HowToApply : null, r.HasKind ? r.Kind : null,
            r.HasCheckId ? r.CheckId : null, r.HasCheckArgs ? r.CheckArgs : null,
            r is { HasExpiresAt: true, ExpiresAt: not 0 } ? DateTimeOffset.FromUnixTimeMilliseconds(r.ExpiresAt) : null,
            r is { HasExpiresAt: true, ExpiresAt: 0 })
        {
            TriggerTool = r.HasTriggerTool ? r.TriggerTool : null,
            TriggerMatch = r.HasTriggerMatch ? r.TriggerMatch : null,
            TriggerSubagents = r.HasTriggerSubagents ? r.TriggerSubagents : null
        };
        if (patch == new FactPatch())
            throw new RefusedException("nothing to update: give at least one field");
        var old = Ref(r.Fact);
        await RequireVisibleAsync(r.Envelope, old, facts, ct).ConfigureAwait(false);
        // standing is the owner's flag: setting it, or changing it on a fact that has it, is an owner write
        if (r.HasKind && (IsStanding(r.Kind) ||
                          IsStanding((await facts.GetFactAsync(old, ct).ConfigureAwait(false)).Kind)))
            OwnerOnly(call,
                IsStanding(r.Kind) ? "flags a fact standing" : "changes or clears the kind of a standing fact",
                $"aghub fact update {old} --rev {r.ExpectedRevision} --kind {(r.Kind.Length == 0 ? "\"\"" : r.Kind)}");
        // a rule trigger pushes the fact into every session it matches: setting or clearing one is an owner write
        if (r.HasTriggerTool || r.HasTriggerMatch || r.HasTriggerSubagents)
            OwnerOnly(call, "sets or clears a rule trigger",
                $"aghub fact update {old} --rev {r.ExpectedRevision} --trigger-tool <tools> --trigger-match <regex>");
        var from = await ProjectAsync(r.Envelope, "", ct).ConfigureAwait(false);
        // read before the write: a committed update is never answered with a failed scope read
        var answer = await AnswerAsync(r.Envelope, "", "", ct).ConfigureAwait(false);
        var updated = await Actions
            .UpdateFactAsync(old, patch, r.ExpectedRevision, from, HubGrpcService.Context(r.Envelope), ct)
            .ConfigureAwait(false);
        return new Wire.FactReply { Fact = answer.Of(updated) };
    }

    public override async Task<Wire.FactRetireReply> FactRetire(Wire.FactRetireRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var facts = Facts;
        var fact = Ref(r.Fact);
        await RequireVisibleAsync(r.Envelope, fact, facts, ct).ConfigureAwait(false);
        var from = await ProjectAsync(r.Envelope, "", ct).ConfigureAwait(false);
        await Actions.RetireFactAsync(fact, Known(r.Reason), null, from, HubGrpcService.Context(r.Envelope), ct)
            .ConfigureAwait(false);
        return new Wire.FactRetireReply();
    }

    public override async Task<Wire.FactReply> FactShow(Wire.FactShowRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var facts = Facts;
        var fact = Ref(r.Fact);
        // the scope first: a fact of another organisation is not read at all, as it is now or as it was
        await RequireVisibleAsync(r.Envelope, fact, facts, ct, r.Org).ConfigureAwait(false);
        FactView view;
        if (r.AsOf == 0)
        {
            view = await facts.GetFactAsync(fact, ct).ConfigureAwait(false);
            // when it began to show check: by age or expiry, only for the fact as it is now
            if ((await facts.AgedAsync([view.Id], ct).ConfigureAwait(false)).TryGetValue(view.Id, out var since))
                view = view with { AgedSince = since };
        }
        else
        {
            var at = DateTimeOffset.FromUnixTimeMilliseconds(r.AsOf);
            view = await facts.FactAsOfAsync(fact, at, ct).ConfigureAwait(false)
                   ?? throw new NotFoundException(
                       $"{fact} did not exist at {at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture)}");
        }

        // a session asking for a pushed or hinted fact has used it; queued, so the read neither waits for nor fails on the write
        if (r.AsOf == 0 && usage is not null && r.Envelope?.Session is { Length: > 0 } session)
            usage.Note(session, fact.Id, HubGrpcService.Context(r.Envelope));
        return new Wire.FactReply
        {
            Fact = (await AnswerAsync(r.Envelope, "", r.Org, ct).ConfigureAwait(false)).Of(view)
        };
    }

    public override async Task<Wire.FactListReply> FactList(Wire.FactListRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var facts = Facts;
        // whose facts, as find sees them: a named organisation's, else the project's (explicit or the cwd's), else personal ones only
        var scope = await ScopeAsync(r.Envelope, r.ProjectKey, r.Org, ct).ConfigureAwait(false);
        var type = r.Type.Length > 0
            ? ParseType(r.Type) ??
              throw new RefusedException($"fact type '{r.Type}' is not one of {string.Join(", ", TypeNames)}")
            : (FactType?)null;
        var query = new FactQuery(scope, Type: type, IncludeRetired: r.IncludeRetired, StaleOnly: r.StaleOnly,
            Card: Known(r.Card), Limit: Limit(r.Limit, 50),
            AfterId: r.AfterId, Kind: Known(r.Kind.Trim()), AgedOnly: r.Aged);
        var page = await facts.ListFactsAsync(query, ct).ConfigureAwait(false);
        var answer = await FactAnswer.ForAsync(scope, ubt, _services, ct).ConfigureAwait(false);
        var reply = new Wire.FactListReply { Remaining = page.Remaining };
        reply.Facts.Add(page.Facts.Select(answer.Of));
        return reply;
    }

    /// <summary>
    ///     Owner only, a dry run too: a dry run holds the writer for its whole length (one transaction, rolled back), and a
    ///     writing import takes it batch after batch (<see cref="MemoryImporter.BatchCards" /> card files at most in one
    ///     transaction, the
    ///     writes of others between them). Each committed batch is logged; the reply says how many there were.
    /// </summary>
    public override async Task<Wire.MemoryImportReply> MemoryImport(Wire.MemoryImportRequest r, ServerCallContext call)
    {
        var act = Actions;
        var batches = 0;
        var report = await act.ImportAsync(new OwnerProof.Pipe(call), [.. r.Roots], r.DryRun,
            HubGrpcService.Context(r.Envelope), call.CancellationToken,
            () => batches++).ConfigureAwait(false);
        var reply = ToWire(report);
        reply.Batches = batches;
        return reply;
    }

    public override async Task<Wire.MemoryImportReply> MemoryVerify(Wire.MemoryImportRequest r, ServerCallContext call)
    {
        return ToWire(await Importer
            .VerifyAsync(
                new MemoryImportOptions(Actions.Roots([.. r.Roots]), false) { Configured = config.Roots },
                call.CancellationToken)
            .ConfigureAwait(false));
    }

    /// <summary>
    ///     Owner only: its dry-run import holds the writer for its whole length. Without the search module the pairs are empty
    ///     and <c>vectors_used</c> is false.
    /// </summary>
    public override async Task<Wire.MemoryReportReply> MemoryReport(Wire.MemoryReportRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var import = Importer;
        OwnerOnly(call, "runs the memory report", "aghub memory report");
        var roots = Actions.Roots([]);
        // whose pairs: a named organisation's, else the project's (explicit or the cwd's), else personal facts only (OrgScope)
        var scope = await ScopeAsync(r.Envelope, r.ProjectKey, r.Org, ct).ConfigureAwait(false);
        var report = await import.ImportAsync(new MemoryImportOptions(roots, true) { Configured = config.Roots },
                HubGrpcService.Context(r.Envelope), ct)
            .ConfigureAwait(false);
        var pairs = similar is null
            ? new SimilarReport([], false)
            : await similar.PairsAsync(scope, ct).ConfigureAwait(false);
        var reply = new Wire.MemoryReportReply { Import = ToWire(report), VectorsUsed = pairs.VectorsUsed };
        reply.Similar.Add(pairs.Pairs.Select(p => new Wire.SimilarFact
        { FactA = new FactRef(p.FactA).ToString(), FactB = new FactRef(p.FactB).ToString(), Score = p.Score }));
        return reply;
    }

    /// <summary>
    ///     Owner only (D96): the context's agent comes from <see cref="ICallerIdentity" />, never from the envelope. The older
    ///     of the two
    ///     ids is kept, whichever field names it.
    /// </summary>
    public override async Task<Wire.FactMergeReply> FactMerge(Wire.FactMergeRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var act = Actions;
        var (a, b) = (Ref(r.Keep), Ref(r.Drop));
        // read before the write: a committed merge is never answered with a failed scope read
        var answer = await AnswerAsync(r.Envelope, "", "", ct).ConfigureAwait(false);
        var kept = await act.MergeAsync(new OwnerProof.Pipe(call), a, b, HubGrpcService.Context(r.Envelope), ct)
            .ConfigureAwait(false);
        return new Wire.FactMergeReply { Kept = answer.Of(kept) };
    }

    /// <summary>One-off: the dry run counts for the owner's processes; the write is the owner's (elevated).</summary>
    public override async Task<Wire.BackfillChecksReply> BackfillChecks(Wire.BackfillChecksRequest r,
        ServerCallContext call)
    {
        var facts = Facts;
        var pipe = new OwnerProof.Pipe(call);
        var ctx = HubGrpcService.Context(r.Envelope);
        if (r.Write)
        {
            owner.RequireOwner(pipe, "gives the facts their default checks", "aghub fact backfill-checks --write");
            ctx = ctx with { Agent = OwnerAgent };
        }
        else
        {
            owner.RequireOwnerUser(pipe, "counts the default checks");
        }

        var b = await facts.BackfillChecksAsync(r.Write, ctx, call.CancellationToken).ConfigureAwait(false);
        var reply = new Wire.BackfillChecksReply
        {
            Written = b.Written, Facts = b.Facts, FileExists = b.FileExists, GitRefExists = b.GitRefExists,
            Assigned = b.Assigned
        };
        reply.Skipped.AddRange(b.Skipped.Select(s => new Wire.BackfillSkip { Reason = s.Reason, Count = s.Count }));
        return reply;
    }

    public override async Task<Wire.NextTurnReply> NextTurn(Wire.NextTurnRequest r, ServerCallContext call)
    {
        return new Wire.NextTurnReply
        {
            Turn = await Pusher
                .NextTurnAsync(Session(r.Envelope), HubGrpcService.Context(r.Envelope), call.CancellationToken)
                .ConfigureAwait(false)
        };
    }

    /// <summary>A prompt's push is activity: it warms the embedding worker (<see cref="EmbeddingPrewarm" />).</summary>
    public override async Task<Wire.PushReply> Push(Wire.PushRequest r, ServerCallContext call)
    {
        if (r.StartsTurn)
            prewarm?.OwnerActive();
        var pusher = Pusher;
        var query = new PushQuery(Session(r.Envelope), r.Envelope?.Cwd ?? "", [.. r.Paths], [.. r.TaskIds],
            [.. r.Words])
        {
            StartsTurn = r.StartsTurn,
            Acks = r.Acks,
            FactRefs = [.. r.FactRefs.Select(x => FactRef.TryParse(x, out var f) ? f.Id : 0).Where(id => id > 0)],
            // the caller is untrusted: the goal is made one bounded line here, whatever was sent
            Goal = Known(Wire.GoalPin.OneLine(r.Goal)),
            GoalReplaces = r.GoalReplaces,
            Prompt = Known(r.Prompt),
            // the caller is untrusted: arguments are matched only as far as a trigger reads them
            Tool = Known(r.ToolName),
            ToolInput = r.ToolInput.Length > FactTriggers.MaxInputChars
                ? r.ToolInput[..FactTriggers.MaxInputChars]
                : r.ToolInput,
            ProjectDir = Known(r.Envelope?.ProjectDir ?? "")
        };
        var result = await pusher.PushAsync(query, HubGrpcService.Context(r.Envelope), call.CancellationToken)
            .ConfigureAwait(false);
        var reply = new Wire.PushReply { Text = result.Text, Truncated = result.Truncated, PushId = result.PushId };
        if (result.Goal is not null)
            reply.Goal = result.Goal;
        reply.FactIds.Add(result.FactIds);
        reply.HintIds.Add(result.HintIds);
        return reply;
    }

    /// <summary>
    ///     The hook printed a push: marked delivered at once, rows written after the reply (<see cref="FactUsageRecorder" />)
    ///     so the hook never waits for the writer.
    /// </summary>
    public override async Task<Wire.PushAckReply> PushAck(Wire.PushAckRequest r, ServerCallContext call)
    {
        var pusher = Pusher;
        var (session, ctx) = (Session(r.Envelope), HubGrpcService.Context(r.Envelope));
        if (pusher.Delivered(session, r.PushId) && usage?.Delivered(session, r.PushId, ctx) != true)
            await pusher.RecordAsync(session, r.PushId, ctx, call.CancellationToken).ConfigureAwait(false);
        return new Wire.PushAckReply();
    }

    /// <summary>
    ///     The deadline for the brief's vector: the caller's less <see cref="PackReserve" />, so a cold or busy worker costs
    ///     the vectors, not the pack.
    /// </summary>
    private static DateTimeOffset? VectorDeadline(DateTime deadline)
    {
        return deadline == DateTime.MaxValue
            ? null
            : new DateTimeOffset(DateTime.SpecifyKind(deadline, DateTimeKind.Utc)) - PackReserve;
    }

    /// <summary>The fact pack of a brief: find ranks by its text, the pusher adds what it names and cuts to the budget.</summary>
    public override async Task<Wire.PackReply> Pack(Wire.PackRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var pusher = Pusher;
        var given = r.DataClass.Trim();
        var dataClass = given.Length == 0
            ? ""
            : PackClasses.FirstOrDefault(c => c.Equals(given, StringComparison.OrdinalIgnoreCase))
              ?? throw new RefusedException(
                  $"data class '{r.DataClass}' is not one of {string.Join(", ", PackClasses)}");
        var found = new List<long>();
        var vectors = false;
        if (search is not null && !string.IsNullOrWhiteSpace(r.Brief))
        {
            // find falls back to full text itself when the vectors cannot answer (D97)
            var key = await ProjectKeyAsync(r.Envelope, "", ct).ConfigureAwait(false);
            var brief = r.Brief.Length > MaxBriefChars ? r.Brief[..MaxBriefChars] : r.Brief;
            var page = await search
                .FindAsync(
                    new HybridQuery(brief, key, false, 10, [HitKind.Fact])
                    { VectorDeadline = VectorDeadline(call.Deadline) }, ct)
                .ConfigureAwait(false);
            vectors = page.VectorsUsed;
            found.AddRange(page.Hits.Select(h => FactRef.TryParse(h.Id, out var f) ? f.Id : 0).Where(id => id > 0));
        }

        var query = new PackQuery(r.Envelope?.Cwd ?? "", [.. r.Paths], [.. r.TaskIds],
            [.. r.FactRefs.Select(x => FactRef.TryParse(x, out var f) ? f.Id : 0).Where(id => id > 0)], found,
            r.BudgetChars)
        {
            Class = dataClass.Length > 0 ? dataClass : null,
            SessionKey = r.Hold ? Session(r.Envelope) : null,
            ProjectDir = Known(r.Envelope?.ProjectDir ?? "")
        };
        var result = await pusher.PackAsync(query, ct).ConfigureAwait(false);
        var reply = new Wire.PackReply
        { Text = result.Text, Truncated = result.Truncated, PushId = result.PushId, VectorsUsed = vectors };
        reply.Facts.Add(result.Facts.Select(f => new Wire.PackFact
        { Id = f.DisplayId, DataClass = f.Class, Anchor = f.Anchor }));
        return reply;
    }

    /// <summary>
    ///     Neighbours up to the limit (one more is read to report <c>truncated</c>), seen as an Atlas question sees them with
    ///     the site's memory rule (architecture 8.1, V6, <see cref="Graphql.GraphMemory" />): what the scope does not see is no node, step or
    ///     edge.
    /// </summary>
    public override async Task<Wire.GraphShowReply> GraphShow(Wire.GraphShowRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var nodes = Graph;
        var limit = Limit(r.Limit, 30);
        if (limit is < 1 or > MaxGraphLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxGraphLimit}");
        var kinds = r.EdgeKinds.Count > 0 ? r.EdgeKinds.ToList() : null;
        var start = Node(r.Node);
        var scope = await ScopeAsync(r.Envelope, "", r.Org, ct).ConfigureAwait(false);
        var orgs = await VisibleOrgsAsync(scope, ct).ConfigureAwait(false);
        var seen = GraphMemory.Of(_services, nodes, scope, orgs);
        var found = await (await seen.EdgesAsync(ct).ConfigureAwait(false))
            .NeighborsAsync(start, Limit(r.Hops, 1), kinds, Math.Min(limit + 1, MaxGraphLimit), ct, orgs: orgs,
                admit: seen.Admit).ConfigureAwait(false);
        var reply = new Wire.GraphShowReply
        { Truncated = found.Count > limit || (limit == MaxGraphLimit && found.Count == MaxGraphLimit) };
        reply.Neighbors.Add(found.Take(limit).Select(n =>
        {
            var w = new Wire.GraphNeighbor
            {
                Node = n.Node.Ref.ToString(), Label = n.Node.Label, Hops = n.Hops, Origin = n.Origin,
                SourcePath = n.SourcePath ?? "",
                IsUnresolved = n.Node.IsUnresolved
            };
            w.Path.Add(n.Path);
            return w;
        }));
        return reply;
    }

    public override async Task<Wire.FindAllReply> FindAll(Wire.FindAllRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var finder = Search;
        // the module's scope rule (HybridQuery): a named organisation replaces the cwd's project for facts, and beside an explicit
        // project is refused; tasks stay the cwd project's unless all projects are asked for
        var orgId = await OrgIdAsync(r.Org, ct).ConfigureAwait(false);
        var key = r.AllProjects ? null : await ProjectKeyAsync(r.Envelope, r.ProjectKey, ct).ConfigureAwait(false);
        var kinds = r.Kinds.Count > 0 ? r.Kinds.Select(ParseKind).Distinct().ToList() : null;
        var query = orgId is not null && r.ProjectKey.Length == 0
            ? new HybridQuery(r.Query, null, r.AllProjects, Limit(r.Limit, 10), kinds, orgId, key)
            : new HybridQuery(r.Query, key, r.AllProjects, Limit(r.Limit, 10), kinds, orgId);
        var page = await finder.FindAsync(query, ct).ConfigureAwait(false);
        var reply = new Wire.FindAllReply
        {
            Remaining = page.Remaining, VectorsUsed = page.VectorsUsed, NoVectorsReason = page.NoVectorsReason ?? ""
        };
        reply.Hits.Add(page.Hits.Select(h =>
        {
            var w = new Wire.FindAllHit
            {
                Kind = h.Kind switch { HitKind.Task => "task", HitKind.Fact => "fact", _ => "session" }, Id = h.Id,
                Title = h.Kind == HitKind.Fact ? Title(h.Title) : h.Title, Snippet = h.Snippet ?? "",
                Score = h.Score, Stale = h.Stale
            };
            w.Sources.Add(h.Sources);
            if (h.Cosine is { } cosine)
                w.Cosine = cosine; // unset when the vector search scored none
            return w;
        }));
        return reply;
    }

    /// <summary>
    ///     The shadow report and flip gate (D92) for one directory or all the caller's scope sees. Read only; lines name
    ///     paths, line numbers and reasons, never a card's words.
    /// </summary>
    public override async Task<Wire.RoundTripReply> RoundTrip(Wire.RoundTripRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var dirs = Directories;
        var paths = r.Directory.Length > 0
            ? [r.Directory]
            : await ScopedDirectoriesAsync(dirs, r, ct).ConfigureAwait(false);
        var reply = new Wire.RoundTripReply();
        foreach (var path in paths)
        {
            var trip = await dirs.RoundTripAsync(path, ct).ConfigureAwait(false);
            reply.Directories++;
            reply.Files += trip.Files;
            reply.Equal += trip.Equal;
            reply.Differences.Add(trip.Differences.Select(MemoryDirectories.Line));
            reply.Unreadable.Add(trip.Unreadable);
        }

        return reply;
    }

    /// <summary>
    ///     The directories a round trip of no named directory walks: those of the caller's scope (
    ///     <see cref="ScopeAsync" />).
    /// </summary>
    private async Task<IReadOnlyList<string>> ScopedDirectoriesAsync(IMemoryDirectories dirs, Wire.RoundTripRequest r,
        CancellationToken ct)
    {
        var scope = await ScopeAsync(r.Envelope, r.ProjectKey, r.Org, ct).ConfigureAwait(false);
        var personal = (await ubt.OrgsAsync(ct).ConfigureAwait(false)).Where(o => o.DataClass == DataClass.Personal)
            .Select(o => o.Id).ToHashSet();
        var projectOrg = scope.ProjectId is { } pid
            ? (await ubt.ProjectsAsync(ct).ConfigureAwait(false)).First(p => p.Id == pid).OrgId
            : (long?)null;
        return
        [
            .. (await dirs.ListAsync(ct).ConfigureAwait(false)).Where(d =>
                MemoryScopes.DirectorySeen(scope, d.OrgId, d.ProjectId, personal, projectOrg))
            .Select(d => d.Path)
        ];
    }

    /// <summary>Owner only (D92): one directory, refused while its round trip differs or the hub cannot write it.</summary>
    public override async Task<Wire.FlipReply> Flip(Wire.FlipRequest r, ServerCallContext call)
    {
        return FlipReply(await Actions.SwitchAsync(new OwnerProof.Pipe(call), r.Directory,
                HubGrpcService.Context(r.Envelope), null, call.CancellationToken)
            .ConfigureAwait(false));
    }

    /// <summary>Owner only: back to the shadow phase; no file is touched.</summary>
    public override async Task<Wire.FlipReply> Unflip(Wire.FlipRequest r, ServerCallContext call)
    {
        return FlipReply(await Actions.SwitchBackAsync(new OwnerProof.Pipe(call), r.Directory,
                HubGrpcService.Context(r.Envelope), call.CancellationToken)
            .ConfigureAwait(false));
    }

    /// <summary>Owner only: a one-time passkey enrolment link (D106). Not gated by the memory switch.</summary>
    public override async Task<Wire.SiteEnrollReply> SiteEnroll(Wire.SiteEnrollRequest r, ServerCallContext call)
    {
        OwnerOnly(call, "prints a passkey enrolment link", "aghub site enroll");
        if (siteOptions is { BusyPort: { } busy })
            throw new RefusedException(HubGrpcService.SiteProblem(busy));
        if (site is null || siteOptions is not { Port: > 0 })
            throw new RefusedException("the site is off on this hub: aghub install sets Hub:SitePort");
        var link = await site.IssueEnrollTokenAsync(EnrollLifetime,
                HubGrpcService.Context(r.Envelope) with { Agent = OwnerAgent }, call.CancellationToken)
            .ConfigureAwait(false);
        return new Wire.SiteEnrollReply
        {
            Token = link.Token, ExpiresUnixMs = link.ExpiresAt.ToUnixTimeMilliseconds(), SitePort = siteOptions.Port
        };
    }

    /// <summary>Owner only: a one-time link to a read-only site session; both end after <c>minutes</c> (1-480, 0 = 120).</summary>
    public override async Task<Wire.SiteSigninLinkReply> SiteSigninLink(Wire.SiteSigninLinkRequest r,
        ServerCallContext call)
    {
        OwnerOnly(call, "prints a read-only site sign-in link", "aghub site signin-link");
        var minutes = r.Minutes == 0 ? SigninLinkMinutes : r.Minutes;
        if (minutes is < 1 or > SigninLinkMaxMinutes)
            throw new RefusedException(
                $"--minutes is {r.Minutes}: a read-only sign-in link lives 1 to {SigninLinkMaxMinutes} minutes");
        if (siteOptions is { BusyPort: { } busy })
            throw new RefusedException(HubGrpcService.SiteProblem(busy));
        if (site is null || siteOptions is not { Port: > 0 })
            throw new RefusedException("the site is off on this hub: aghub install sets Hub:SitePort");
        // the caller's agent and session go on the link for the session's popover; the write itself is the owner's
        var caller = HubGrpcService.Context(r.Envelope);
        var link = await site
            .IssueSigninLinkAsync(minutes, caller.Agent, caller with { Agent = OwnerAgent }, call.CancellationToken)
            .ConfigureAwait(false);
        return new Wire.SiteSigninLinkReply
        {
            Token = link.Token, ExpiresUnixMs = link.ExpiresAt.ToUnixTimeMilliseconds(), SitePort = siteOptions.Port,
            Minutes = link.Minutes
        };
    }

    /// <summary>
    ///     Read only: one named directory's state for any caller (the installer asks), every directory's for the owner.
    ///     Matched by path or real path.
    /// </summary>
    public override async Task<Wire.FlipStateReply> FlipState(Wire.FlipRequest r, ServerCallContext call)
    {
        var dirs = Directories;
        // every directory's state is the owner's view
        if (r.Directory.Length == 0)
            OwnerOnly(call, "lists every memory directory's state", "aghub memory flipped");
        var key = r.Directory.Length > 0 ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(r.Directory)) : null;

        bool Named(string? path)
        {
            return path is { Length: > 0 } && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)),
                key, StringComparison.OrdinalIgnoreCase);
        }

        var reply = new Wire.FlipStateReply();
        foreach (var view in await dirs.ListAsync(call.CancellationToken).ConfigureAwait(false))
            if (key is null || Named(view.Path) || Named(view.RealPath))
                reply.Directories.Add(FlipReply(view));
        return reply;
    }

    private static Wire.FlipReply FlipReply(DirectoryView view)
    {
        var reply = new Wire.FlipReply
        {
            State = view.State == DirectoryState.Flipped ? "flipped" : "shadow", Directory = view.Path,
            Cards = view.Cards
        };
        reply.NotWritten.Add(view.NotWritten.Select(s => $"{s.Path}: {s.Reason}"));
        return reply;
    }

    /// <summary>The hook ping and watcher way in (D32): any caller; the reply carries counts and ids, never a card's words.</summary>
    public override async Task<Wire.FileChangedReply> FileChanged(Wire.FileChangedRequest r, ServerCallContext call)
    {
        var flow = BackFlow;
        var result = await flow.FileChangedAsync(r.Path, HubGrpcService.Context(r.Envelope), call.CancellationToken)
            .ConfigureAwait(false);
        var reply = new Wire.FileChangedReply
        {
            OwnWrite = result.OwnWrite, Kept = result.Kept, Updated = result.Updated, Inserted = result.Inserted,
            Retired = result.Retired
        };
        reply.Conflicts.Add(result.Conflicts.Select(c => c.Split(':')[0]));
        return reply;
    }

    /// <summary>
    ///     The open conflicts the caller's scope sees (as <c>fact list</c>): the organisations a read of that scope
    ///     walks.
    /// </summary>
    public override async Task<Wire.MemoryConflictsReply> MemoryConflicts(Wire.MemoryConflictsRequest r,
        ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var dirs = Directories;
        var scope = await ScopeAsync(r.Envelope, r.ProjectKey, r.Org, ct).ConfigureAwait(false);
        var orgs = await VisibleOrgsAsync(scope, ct).ConfigureAwait(false);
        var names = await NamesAsync(ct).ConfigureAwait(false);
        var reply = new Wire.MemoryConflictsReply();
        foreach (var c in await dirs.ConflictsAsync(r.Directory.Length > 0 ? r.Directory : null, [.. orgs], ct)
                     .ConfigureAwait(false))
            reply.Conflicts.Add(new Wire.MemoryConflict
            {
                Id = c.Id, Card = c.Card, HubFact = c.HubFact ?? "", FileFact = c.FileFact ?? "", HubText = c.HubText,
                FileText = c.FileText, Notice = c.Notice,
                DetectedAt = c.DetectedAt.ToUnixTimeMilliseconds(),
                Org = names.Orgs.GetValueOrDefault(c.OrgId, c.OrgId.ToString(CultureInfo.InvariantCulture))
            });
        return reply;
    }

    /// <summary>
    ///     <c>aghub atlas</c> questions (D86) from the cwd's project, scoped by <see cref="GraphScopes.AtlasScopeAsync" />
    ///     with the Graph place's rule, as the site's reads.
    /// </summary>
    public override async Task<Wire.AtlasReply> Atlas(Wire.AtlasRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var service = atlas ?? throw Off("atlas", "Graph:Enabled");
        var question = r.Question switch
        {
            "depends-on" => AtlasQuestion.DependsOn,
            "depended-on-by" => AtlasQuestion.DependedOnBy,
            "runs" => AtlasQuestion.Runs,
            "decisions" => AtlasQuestion.Decisions,
            _ => throw new RefusedException(
                $"atlas question '{r.Question}' is not known: depends-on, depended-on-by, runs or decisions")
        };
        var project = await ProjectAsync(r.Envelope, "", ct).ConfigureAwait(false);
        var nodes = Graph;
        var scope = await GraphScopes.AtlasScopeAsync(ubt, memory, project?.Key, null, ct,
                (resolved, orgs, c) => GraphMemory.Of(_services, nodes, resolved, orgs).AtlasAsync(c))
            .ConfigureAwait(false);
        var answer = await service
            .AskAsync(new AtlasQuery(question, r.Subject, Limit(r.Limit, 30), project?.Key), ct, scope)
            .ConfigureAwait(false);
        return new Wire.AtlasReply { Text = answer.Text, Rows = answer.Rows, Truncated = answer.Truncated };
    }

    /// <summary>
    ///     <c>aghub atlas push</c>: owner only, the plan too since it names repositories. No idempotency key is carried: a push
    ///     is one write per slot, and one key would replay the first result; a re-push replaces each slot.
    /// </summary>
    public override async Task<Wire.AtlasPushReply> AtlasPush(Wire.AtlasPushRequest r, ServerCallContext call)
    {
        OwnerOnly(call, "pushes the Atlas",
            "aghub atlas push"); // first: a caller who is not the owner learns nothing of this hub
        var push = atlasPush ?? throw Off("atlas", "Graph:Enabled");
        var ctx = HubGrpcService.Context(r.Envelope) with { Agent = OwnerAgent, IdempotencyKey = null };
        return await push.PushAsync(r, ctx, call.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     <c>aghub atlas refresh</c> (D169, D183): queues or joins a refresh run for any process of the owner's account
    ///     (<see cref="OwnerRule.RequireOwnerUser" />). Nothing of the request is read. <c>wait</c> replies with the generation,
    ///     never the outcome text, which names repositories.
    /// </summary>
    public override async Task<Wire.AtlasRefreshReply> AtlasRefresh(Wire.AtlasRefreshRequest r, ServerCallContext call)
    {
        owner.RequireOwnerUser(new OwnerProof.Pipe(call), "asks for an Atlas refresh");
        var requests = refreshes ?? throw Off("atlas refresh", "Scheduling:Enabled");
        var answer = await requests.RequestAsync(call.CancellationToken).ConfigureAwait(false);
        if (answer.NotQueued is { } why)
            throw new RefusedException(why); // the job is disabled or not on this hub: said, never a silent "queued"
        var reply = new Wire.AtlasRefreshReply
        { Queued = answer.Queued, Coalesced = answer.Coalesced, RunningSinceUnixMs = answer.SinceUnixMs };
        if (!r.Wait)
            return reply;
        var ended = await answer.Run!.WaitAsync(call.CancellationToken).ConfigureAwait(false);
        if (ended.NotRun is { } notRun)
            throw
                new RefusedException(
                    notRun); // disabled while it waited for its turn: said as at the request, never "the run failed"
        (reply.Completed, reply.Ok, reply.GenerationId) = (true, ended.Ok, ended.GenerationId);
        return reply;
    }

    /// <summary><c>aghub atlas views</c>: the site's <c>atlasHome</c> read for the request's scope.</summary>
    public override async Task<Wire.AtlasHomeReply> AtlasHome(Wire.AtlasHomeRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var service = atlas ?? throw Off("atlas", "Graph:Enabled");
        var (scope, _, name) = await AtlasReadScopeAsync(r.Envelope, r.Scope, ct).ConfigureAwait(false);
        var home = await AtlasQueries.HomeOfAsync(service, scope, Time, ct).ConfigureAwait(false);
        var reply = new Wire.AtlasHomeReply
        {
            ReadAtUnixMs = home.ReadAt.ToUnixTimeMilliseconds(), Scope = name,
            Generation = GenerationOf(home.Generation)
        };
        foreach (var c in home.Views)
        {
            var card = new Wire.AtlasHomeCard
            {
                View = AtlasViewNames[(int)c.View], Capped = c.Capped,
                GeneratedAtUnixMs = c.GeneratedAt?.ToUnixTimeMilliseconds() ?? 0, Stale = c.Stale ?? ""
            };
            card.Units.AddRange(c.Units.Select(u => new Wire.AtlasHomeUnit { Unit = u.Unit, Count = u.Count }));
            reply.Views.Add(card);
        }

        return reply;
    }

    /// <summary><c>aghub atlas view</c>: the site's <c>atlasView</c> raw set; the CLI derives the view with the site's functions.</summary>
    public override async Task<Wire.AtlasViewReply> AtlasView(Wire.AtlasViewRequest r, ServerCallContext call)
    {
        var ct = call.CancellationToken;
        var service = atlas ?? throw Off("atlas", "Graph:Enabled");
        var index = Array.IndexOf(AtlasViewNames, r.View);
        if (index < 0)
            throw new RefusedException($"atlas view '{r.View}' is not known: {string.Join(", ", AtlasViewNames)}");
        var (scope, work, name) = await AtlasReadScopeAsync(r.Envelope, r.Scope, ct).ConfigureAwait(false);
        DateTimeOffset? asOf = r.HasAsOfUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(r.AsOfUnixMs) : null;
        var set = await AtlasQueries.SetOfAsync(service, (AtlasViewId)index, scope, work, asOf, Time, ct)
            .ConfigureAwait(false);
        var reply = new Wire.AtlasViewReply
        {
            View = r.View, NodesCapped = set.NodesCapped, EdgesCapped = set.EdgesCapped, EdgesTotal = set.EdgesTotal,
            AttrsCapped = set.AttrsCapped,
            Generation = GenerationOf(set.Generation), ReadAtUnixMs = set.ReadAt.ToUnixTimeMilliseconds(), Scope = name
        };
        if (set.AsOf is { } at)
            reply.AsOfUnixMs = at.ToUnixTimeMilliseconds();
        foreach (var n in set.Nodes)
        {
            var node = new Wire.AtlasViewNode
            { Ref = n.Ref, Kind = n.Kind, Key = n.Key, Label = n.Label, Work = n.Work, Unresolved = n.Unresolved };
            foreach (var a in n.Attrs)
            {
                var attr = new Wire.AtlasViewAttr { Origin = a.Origin, SourcePath = a.SourcePath, Json = a.Json };
                if (a.Line is { } l)
                    attr.Line = l;
                node.Attrs.Add(attr);
            }

            if (n.SourcePath is { } path)
                node.SourcePath = path;
            if (n.Line is { } line)
                node.Line = line;
            if (n.SourceChanged is { } changed)
                (node.SourceChangedPath, node.SourceChangedAtUnixMs) =
                    (changed.Path, changed.At.ToUnixTimeMilliseconds());
            if (n.OffSwitch is { } off)
                node.OffSwitch = off;
            node.ProjectKeys.AddRange(n.ProjectKeys);
            reply.Nodes.Add(node);
        }

        foreach (var e in set.Edges)
        {
            var edge = new Wire.AtlasViewEdge
            { Id = e.Id, From = e.From, To = e.To, Kind = e.Kind, Origin = e.Origin, Work = e.Work };
            if (e.SourcePath is { } path)
                edge.SourcePath = path;
            if (e.Line is { } line)
                edge.Line = line;
            if (e.Attrs is { } attrs)
                edge.Attrs = attrs;
            reply.Edges.Add(edge);
        }

        return reply;
    }

    /// <summary>
    ///     The scope a pipe read names, as the site's <c>?project=</c> and <c>?org=</c>; neither and not All projects: the
    ///     cwd's project.
    /// </summary>
    private async Task<(AtlasScope Scope, HashSet<long> Work, string Name)> AtlasReadScopeAsync(Wire.Envelope? envelope,
        Wire.AtlasScopeArgs? args, CancellationToken ct)
    {
        var project = args?.Project.Trim() ?? "";
        var org = args?.Org.Trim() ?? "";
        if (args?.AllProjects == true && project.Length > 0)
            throw new RefusedException("All projects names no project: drop the project or All projects");
        if (project.Length == 0 && org.Length == 0 && args?.AllProjects != true)
            project = (await ProjectAsync(envelope, "", ct).ConfigureAwait(false))?.Key ?? "";
        var (scope, work) = await AtlasQueries.ScopeAsync(_services, Graph, project.Length > 0 ? project : null,
                org.Length > 0 ? org : null, ct)
            .ConfigureAwait(false);
        var name = (project.Length > 0, org.Length > 0) switch
        {
            (true, true) => $"project {project}, org {org}",
            (true, false) => $"project {project}",
            (false, true) => $"org {org}",
            _ => "all projects"
        };
        return (scope, work, name);
    }

    private static Wire.AtlasGenerationInfo? GenerationOf(SiteAtlasGeneration? g)
    {
        return g is null
            ? null
            : new Wire.AtlasGenerationInfo
            {
                Id = SiteAtlasGeneration.IdOf(g.Id), StartedAtUnixMs = g.StartedAt.ToUnixTimeMilliseconds(),
                AtUnixMs = g.At.ToUnixTimeMilliseconds(), By = g.By,
                Slots = g.Slots, Added = g.Added, Removed = g.Removed, Dropped = g.Dropped,
                AttrsChanged = g.AttrsChanged, Problems = g.Problems, Notes = g.Notes,
                Counted = g.Counted
            };
    }

    /// <summary>
    ///     Refuses a caller that is not the owner by the transport (D65): an elevated session of the owner's account
    ///     (<see cref="OwnerRule" />). The envelope grants nothing.
    /// </summary>
    private void OwnerOnly(ServerCallContext call, string does, string command)
    {
        owner.RequireOwner(new OwnerProof.Pipe(call), does, command);
    }

    /// <summary>The stricter of a card's organisation and a project's; the card's when neither is (a fact lives in its card).</summary>
    private async Task<long> StricterAsync(long cardOrg, long projectOrg, CancellationToken ct)
    {
        var classes = (await ubt.OrgsAsync(ct).ConfigureAwait(false)).ToDictionary(o => o.Id, o => o.DataClass);
        return classes.GetValueOrDefault(projectOrg, DataClass.Work) >
               classes.GetValueOrDefault(cardOrg, DataClass.Work)
            ? projectOrg
            : cardOrg;
    }

    /// <summary>
    ///     The first line of a fact's text, at most <see cref="MaxTitle" /> characters, cut at a text element with
    ///     <c>…</c>.
    /// </summary>
    internal static string Title(string text)
    {
        var line = text.Split('\n')[0].TrimEnd('\r');
        var whole = line.Length == text.TrimEnd('\r', '\n').Length;
        if (line.Length < MaxTitle || (whole && line.Length == MaxTitle))
            return whole ? line : line + "…";
        var cut = 0;
        var e = StringInfo.GetTextElementEnumerator(line);
        while (e.MoveNext() && e.ElementIndex + e.GetTextElement().Length <= MaxTitle - 1)
            cut = e.ElementIndex + e.GetTextElement().Length;
        return line[..cut] + "…";
    }

    private static string Session(Wire.Envelope? e)
    {
        return e?.Session is { Length: > 0 } s
            ? s
            : throw new RefusedException("a turn belongs to a session: the envelope names none");
    }

    private static FactRef Ref(string text)
    {
        return FactRef.Parse(text.Length > 2 && text.StartsWith("f-", StringComparison.Ordinal)
            ? "F-" + text[2..]
            : text);
    }

    /// <summary>
    ///     <c>kind:key</c>, e.g. <c>fact:F-311</c>, <c>task:DEMO-12</c>, <c>file:C:/work/hub/README.md</c> (the key may
    ///     hold colons).
    /// </summary>
    private static NodeRef Node(string text)
    {
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 && colon < text.Length - 1
            ? new NodeRef(text[..colon], text[(colon + 1)..])
            : throw new RefusedException($"'{text}' is not a node: give kind:key, e.g. fact:F-311 or task:DEMO-12");
    }

    private static FactType? ParseType(string text)
    {
        return text.ToUpperInvariant() switch
        {
            "USER" => FactType.User,
            "FEEDBACK" => FactType.Feedback,
            "PROJECT" => FactType.Project,
            "REFERENCE" => FactType.Reference,
            _ => null
        };
    }

    internal static string TypeName(FactType type)
    {
        return type switch
        {
            FactType.User => "user",
            FactType.Feedback => "feedback",
            FactType.Project => "project",
            _ => "reference"
        };
    }

    private static HitKind ParseKind(string text)
    {
        return text switch
        {
            "task" => HitKind.Task,
            "fact" => HitKind.Fact,
            "session" => HitKind.Session,
            _ => throw new RefusedException($"kind '{text}' is not task, fact or session")
        };
    }

    private static string? Known(string s)
    {
        return s.Length == 0 ? null : s;
    }

    /// <summary>The standing kind (<see cref="FactKinds.Standing" />), owner-set; compared without case or blanks.</summary>
    private static bool IsStanding(string? kind)
    {
        return string.Equals(kind?.Trim(), FactKinds.Standing, StringComparison.OrdinalIgnoreCase);
    }

    private static int Limit(int limit, int fallback)
    {
        return limit == 0 ? fallback : limit;
    }

    private static RefusedException NoProject(Wire.Envelope? e)
    {
        return new RefusedException(string.IsNullOrWhiteSpace(e?.Cwd)
            ? "no project given and no directory to find one"
            : $"no project given and {e.Cwd} is in no registered repository");
    }

    private async Task<ProjectView?> ProjectAsync(Wire.Envelope? e, string key, CancellationToken ct)
    {
        if (key.Length > 0)
            return await ProjectByKeyAsync(key, ct).ConfigureAwait(false);
        var dir = Wire.EnvelopeProject.ProjectDirectory(e);
        return string.IsNullOrWhiteSpace(dir) ? null : await ubt.ProjectForPathAsync(dir, ct).ConfigureAwait(false);
    }

    private async Task<string?> ProjectKeyAsync(Wire.Envelope? e, string key, CancellationToken ct)
    {
        return key.Length > 0 ? key : (await ProjectAsync(e, "", ct).ConfigureAwait(false))?.Key;
    }

    private async Task<ProjectView> ProjectByKeyAsync(string key, CancellationToken ct)
    {
        return (await ubt.ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p =>
                   string.Equals(p.Key, key, StringComparison.Ordinal))
               ?? throw new NotFoundException($"project {key} does not exist");
    }

    private async Task<long?> OrgIdAsync(string name, CancellationToken ct)
    {
        return name.Length == 0
            ? null
            : ((await ubt.OrgsAsync(ct).ConfigureAwait(false)).FirstOrDefault(o =>
                   string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase))
               ?? throw new NotFoundException($"organisation {name} does not exist")).Id;
    }

    /// <summary>Whose facts a read sees (<see cref="OrgScope" />): a named organisation's, else the project's, else personal ones.</summary>
    private async Task<OrgScope> ScopeAsync(Wire.Envelope? e, string projectKey, string org, CancellationToken ct)
    {
        return await OrgIdAsync(org, ct).ConfigureAwait(false) is { } orgId
            ? projectKey.Length == 0
                ? OrgScope.Organisation(orgId)
                : throw new RefusedException("name a project or an organisation, not both")
            : OrgScope.ForProject((await ProjectAsync(e, projectKey, ct).ConfigureAwait(false))?.Id);
    }

    /// <summary>
    ///     The organisations whose graph a scope walks: the one named; else the personal ones and the project's own (as
    ///     <c>AtlasService</c> scopes a question).
    /// </summary>
    private Task<IReadOnlyCollection<long>> VisibleOrgsAsync(OrgScope scope, CancellationToken ct)
    {
        return GraphScopes.VisibleOrgsAsync(ubt, scope, ct);
    }

    /// <summary>
    ///     The one gate of every rpc naming a fact: one the caller's scope does not see answers "not visible" with nothing of
    ///     it.
    /// </summary>
    /// <exception cref="NotFoundException">The fact does not exist, or is not seen from the caller's scope.</exception>
    private async Task RequireVisibleAsync(Wire.Envelope? e, FactRef fact, IMemoryService facts, CancellationToken ct,
        string org = "")
    {
        var scope = await ScopeAsync(e, "", org, ct).ConfigureAwait(false);
        if ((await facts.VisibleFactsAsync([fact.Id], scope, ct).ConfigureAwait(false)).Count > 0)
            return;
        await facts.GetFactAsync(fact, ct).ConfigureAwait(false); // a fact that does not exist says so
        throw new NotFoundException(
            $"{fact} is not visible from here: a fact is shown inside its project, or with its organisation named (--org)");
    }

    private async Task<Names> NamesAsync(CancellationToken ct)
    {
        return new Names((await ubt.OrgsAsync(ct).ConfigureAwait(false)).ToDictionary(o => o.Id, o => o.Name),
            (await ubt.ProjectsAsync(ct).ConfigureAwait(false)).ToDictionary(p => p.Id, p => p.Key));
    }

    /// <summary>A fact answer for the caller's scope, through <see cref="FactAnswer" />.</summary>
    private async Task<FactAnswer> AnswerAsync(Wire.Envelope? e, string projectKey, string org, CancellationToken ct)
    {
        var scope = await ScopeAsync(e, projectKey, org, ct).ConfigureAwait(false);
        return await FactAnswer.ForAsync(scope, ubt, _services, ct).ConfigureAwait(false);
    }

    internal static Wire.MemoryImportReply ToWire(MemoryImportReport r)
    {
        var w = new Wire.MemoryImportReply
        {
            DryRun = r.DryRun, Directories = r.Directories, DirectoriesWithoutIndex = r.DirectoriesWithoutIndex,
            Cards = r.Cards,
            SeenThroughJunctions = r.SeenThroughJunctions, ArchivedCards = r.ArchivedCards, Facts = r.Facts,
            FactsClosed = r.FactsClosed,
            UnindexedNotComputed = r.UnindexedNotComputed
        };
        w.CoverageFailures.Add(r.CoverageFailures.Select(c =>
            $"{c.RealPath}:{string.Join(',', c.LostLines.Select(l => l.ToString(CultureInfo.InvariantCulture)))}"));
        w.Dangling.Add(r.Dangling.Select(d =>
            $"{d.FromCard}:{d.Line.ToString(CultureInfo.InvariantCulture)} [[{d.Slug}]]"));
        w.Ambiguous.Add(r.Ambiguous.Select(a => $"{a.FromCard} [[{a.Slug}]] {string.Join(',', a.Candidates)}"));
        w.Merged.Add(r.Merged.Select(m =>
            $"{m.NormalizedHash} {m.Count.ToString(CultureInfo.InvariantCulture)} {string.Join(',', m.Cards)}"));
        w.Unindexed.Add(r.Unindexed.Select(u => Path.Join(u.Directory, u.File)));
        w.LongFacts.Add(r.LongFacts);
        w.RoundTripFailures.Add(r.RoundTripFailures);
        w.UntypedCards.Add(r.UntypedCards);
        foreach (var (org, cards) in r.CardsPerOrg)
            w.CardsPerOrg[org] = cards;
        w.Unreadable.Add(r.Unreadable.Select(u => $"{u.Path}: {u.Reason}"));
        w.GoneCards.Add(r.GoneCards);
        w.WorkTermTimeouts.Add(r.WorkTermTimeouts);
        w.ParseTimeouts.Add(r.ParseTimeouts);
        w.ArchiveConflicts.Add(r.ArchiveConflicts);
        w.OrgsHeld.Add(r.OrgsHeld);
        w.Conflicts.Add(r.Conflicts.Select(c => $"{c.Card}: {c.Notice}"));
        w.NowIndexes.Add(r.NowIndexes);
        return w;
    }

    private sealed record Names(IReadOnlyDictionary<long, string> Orgs, IReadOnlyDictionary<long, string> Projects);
}