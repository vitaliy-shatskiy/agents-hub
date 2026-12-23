using AgentsHub.Storage;

namespace AgentsHub.Graph;

/// <summary>
/// The graph of nodes, edges and fingerprints. Every change goes through the change log.
/// Validation failures throw RefusedException, unknown nodes NotFoundException.
/// </summary>
public interface IGraphService
{
    protected static NotSupportedException Narrowing => new("this graph store cannot narrow an origin's kinds");

    /// <summary>
    /// Creates or revives nodes; returns ids in input order. A node reached by a work organisation becomes work-class
    /// with its live edges; only PlaceNodesAsync takes a task node out of it again.
    /// </summary>
    Task<IReadOnlyList<long>> UpsertNodesAsync(long orgId, IReadOnlyList<NodeDraft> nodes, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>
    /// Puts task nodes in exactly orgId, for their source of truth, the task-link mirror (D153); other kinds or origins
    /// throw ArgumentException. A moved node loses its label and unresolved flag, which a source of the old
    /// organisation
    /// may have set. Only edges classed by their ends alone are classed again. Returns how many nodes moved.
    /// </summary>
    Task<int> PlaceNodesAsync(long orgId, IReadOnlyList<NodeRef> nodes, string origin, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>
    /// Makes the live edges of origin from sourcePath exactly edges, in one transaction. Kept edges keep their
    /// FingerprintSeen; a re-added one resumes its last, so a change in between is not lost. Existing nodes keep their
    /// organisation and label. An edge is work-class when its source or either end is. sourcePath must be normalised.
    /// </summary>
    Task<EdgeDiff> ReplaceEdgesAsync(long orgId, string origin, string sourcePath, IReadOnlyList<EdgeDraft> edges,
        ChangeContext ctx,
        CancellationToken ct, IReadOnlyList<NodeDraft>? nodes = null);

    /// <summary>
    /// With the slot's node attributes (D165): null leaves the rows alone, a list, empty included, replaces them.
    /// A line that moved alone counts as unchanged (D166). Invalid or oversized attributes refuse the whole slot.
    /// </summary>
    Task<EdgeDiff> ReplaceEdgesAsync(long orgId, string origin, string sourcePath, IReadOnlyList<EdgeDraft> edges,
        IReadOnlyList<NodeDraft>? nodes,
        IReadOnlyList<NodeAttrDraft>? attrs, ChangeContext ctx, CancellationToken ct);

    /// <summary>
    /// Many slots in one writer transaction, each as its own call would write it; all are checked first, and a failure
    /// writes none. Returns each slot's diff, in order.
    /// </summary>
    Task<IReadOnlyList<EdgeDiff>> ReplaceEdgesManyAsync(IReadOnlyList<EdgeSlot> slots, ChangeContext ctx,
        CancellationToken ct);

    Task<bool> SetFingerprintAsync(NodeRef node, string? fingerprint, ChangeContext ctx, CancellationToken ct);

    Task<NodeView?> NodeAsync(NodeRef node, CancellationToken ct);

    /// <summary>
    /// Live neighbours within 1 to 3 hops, each once, nearest first then by id, at most 200; null edgeKinds = every
    /// kind. With orgs nothing of another organisation is seen or walked through; null orgs is for the hub's own
    /// readers,
    /// which scope the result themselves. A node admit refuses is treated the same way as one out of scope.
    /// </summary>
    Task<IReadOnlyList<NeighborView>> NeighborsAsync(NodeRef start, int hops, IReadOnlyList<string>? edgeKinds,
        int limit, CancellationToken ct,
        WalkDirection direction = WalkDirection.Both, IReadOnlyCollection<long>? orgs = null, AdmitNodes? admit = null);

    /// <summary>
    /// One walk from several starts, so a caller with a tight time budget pays one read; unknown starts are skipped and
    /// starts are not returned. It sees every organisation.
    /// </summary>
    Task<IReadOnlyList<NeighborView>> NeighborsOfAnyAsync(IReadOnlyList<NodeRef> starts, int hops,
        IReadOnlyList<string> edgeKinds, int limit, CancellationToken ct);

    /// <summary>The keys among keys of live nodes with a live edge of edgeKind to a live node, in one read.</summary>
    async Task<IReadOnlySet<string>> WithEdgeOutAsync(string nodeKind, IReadOnlyCollection<string> keys,
        string edgeKind, CancellationToken ct)
    {
        // a wrapper's fallback, one walk per key; GraphService answers in one read
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in keys.Distinct(StringComparer.Ordinal))
            try
            {
                if ((await NeighborsAsync(new NodeRef(nodeKind, key), 1, [edgeKind], 1, ct, WalkDirection.Out)
                        .ConfigureAwait(false)).Count > 0)
                    found.Add(key);
            }
            catch (NotFoundException)
            {
                // no such node: it has no edge
            }

        return found;
    }

    /// <summary>The live edges of kind into any of targets: what a changed source makes stale.</summary>
    Task<IReadOnlyList<CitingEdge>> EdgesToAsync(IReadOnlyList<NodeRef> targets, string kind, CancellationToken ct);

    /// <summary>
    /// Nodes of orgs an agent may mean by text, ASCII case-insensitive: keys equal to it or ending with it after a
    /// separator, then labels equal to it; at most 200. A blank text is refused. admit and origins filter before the
    /// limit, so it counts only what the caller may see.
    /// </summary>
    Task<IReadOnlyList<NodeMatch>> FindNodesAsync(string text, int limit, IReadOnlyCollection<long> orgs,
        CancellationToken ct, string? kind = null,
        AdmitNodes? admit = null, IReadOnlyCollection<string>? origins = null,
        IReadOnlyCollection<string>? nodeKinds = null);

    /// <summary>How many nodes FindNodesAsync would find with no limit, under the same filters.</summary>
    Task<int> CountNodesAsync(string text, IReadOnlyCollection<string>? origins, IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyCollection<long> orgs,
        AdmitNodes? admit, CancellationToken ct);

    /// <summary>FindNodesAsync with origins narrowed to kinds, as ParsedSetNarrowedAsync.</summary>
    Task<IReadOnlyList<NodeMatch>> FindNodesNarrowedAsync(string text, int limit, IReadOnlyCollection<long> orgs,
        IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds, IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds,
        CancellationToken ct, string? kind = null,
        AdmitNodes? admit = null)
    {
        return Unnarrowed(originKinds)
            ? FindNodesAsync(text, limit, orgs, ct, kind, admit, origins, nodeKinds)
            : throw Narrowing;
    }

    /// <summary>CountNodesAsync with origins narrowed to kinds.</summary>
    Task<int> CountNodesNarrowedAsync(string text, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
        AdmitNodes? admit, CancellationToken ct)
    {
        return Unnarrowed(originKinds) ? CountNodesAsync(text, origins, nodeKinds, orgs, admit, ct) : throw Narrowing;
    }

    /// <summary>
    /// The set of a view (D167): the live edges of origins between nodes of orgs, and those nodes plus every node with
    /// an attribute row of origins. At most 2,000 nodes, a fair share per kind, and 6,000 edges; EdgesTotal counts
    /// before either cut.
    /// </summary>
    Task<ParsedSet> ParsedSetAsync(IReadOnlyCollection<string> origins, IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyCollection<long> orgs, int nodeLimit,
        int edgeLimit, CancellationToken ct, AdmitNodes? admit = null, IReadOnlyList<SetField>? keep = null);

    /// <summary>
    /// As ParsedSetAsync, where an origin in originKinds brings only nodes of its kinds; empty narrows nothing.
    /// The other reads taking originKinds follow the same rule.
    /// </summary>
    Task<ParsedSet> ParsedSetNarrowedAsync(IReadOnlyCollection<string> origins, IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs, int nodeLimit,
        int edgeLimit, CancellationToken ct,
        AdmitNodes? admit = null, IReadOnlyList<SetField>? keep = null)
    {
        return Unnarrowed(originKinds)
            ? ParsedSetAsync(origins, nodeKinds, orgs, nodeLimit, edgeLimit, ct, admit, keep)
            : throw Narrowing;
    }

    /// <summary>Whether originKinds narrows nothing, so a store without the narrowing can answer.</summary>
    protected static bool Unnarrowed(IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds)
    {
        return (originKinds ?? throw new ArgumentNullException(nameof(originKinds))).Count == 0;
    }

    /// <summary>
    /// ParsedSetAsync's set as it was at at (D170), a change written at that instant included. Organisation and admit
    /// are today's, so a node that is work now never shows in a personal view of the past.
    /// </summary>
    Task<ParsedSet> ParsedSetAtAsync(IReadOnlyCollection<string> origins, IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyCollection<long> orgs, DateTimeOffset at,
        int nodeLimit, int edgeLimit, CancellationToken ct, AdmitNodes? admit = null,
        IReadOnlyList<SetField>? keep = null)
    {
        throw new NotSupportedException("this graph store cannot read the past");
    }

    /// <summary>ParsedSetAtAsync with origins narrowed to kinds.</summary>
    Task<ParsedSet> ParsedSetAtNarrowedAsync(IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
        DateTimeOffset at, int nodeLimit, int edgeLimit,
        CancellationToken ct, AdmitNodes? admit = null, IReadOnlyList<SetField>? keep = null)
    {
        return Unnarrowed(originKinds)
            ? ParsedSetAtAsync(origins, nodeKinds, orgs, at, nodeLimit, edgeLimit, ct, admit, keep)
            : throw Narrowing;
    }

    /// <summary>
    ///     One node of ParsedSetAtAsync's selection before any cut; null when it is not in the selection then.
    /// </summary>
    Task<ParsedNodeAt?> ParsedNodeAtAsync(NodeRef node, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds, IReadOnlyCollection<long> orgs,
        DateTimeOffset at, CancellationToken ct, AdmitNodes? admit = null)
    {
        throw new NotSupportedException("this graph store cannot read the past");
    }

    /// <summary>ParsedNodeAtAsync with origins narrowed to kinds.</summary>
    Task<ParsedNodeAt?> ParsedNodeAtNarrowedAsync(NodeRef node, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
        DateTimeOffset at, CancellationToken ct, AdmitNodes? admit = null)
    {
        return Unnarrowed(originKinds)
            ? ParsedNodeAtAsync(node, origins, nodeKinds, orgs, at, ct, admit)
            : throw Narrowing;
    }

    /// <summary>
    /// Per directory (at most 200, in input order), the keys of live tasks linked to a live file under it (D171);
    /// with admit, only through a file it admits.
    /// </summary>
    Task<IReadOnlyList<IReadOnlyList<string>>> TasksTouchingAsync(IReadOnlyList<string> directories,
        IReadOnlyCollection<long> orgs, CancellationToken ct,
        AdmitNodes? admit = null)
    {
        throw new NotSupportedException("this graph store has no Atlas overlay");
    }

    /// <summary>
    ///     The counts of ParsedSetAsync's set without building it; only the attribute fields named are read.
    /// </summary>
    Task<ParsedSetCounts> ParsedSetCountsAsync(IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds, IReadOnlyCollection<long> orgs,
        int nodeLimit, int edgeLimit, IReadOnlyList<SetField> fields, CancellationToken ct, AdmitNodes? admit = null);

    /// <summary>ParsedSetCountsAsync with origins narrowed to kinds.</summary>
    Task<ParsedSetCounts> ParsedSetCountsNarrowedAsync(IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs, int nodeLimit,
        int edgeLimit, IReadOnlyList<SetField> fields,
        CancellationToken ct, AdmitNodes? admit = null)
    {
        return Unnarrowed(originKinds)
            ? ParsedSetCountsAsync(origins, nodeKinds, orgs, nodeLimit, edgeLimit, fields, ct, admit)
            : throw Narrowing;
    }

    /// <summary>
    /// Attribute rows of origins on the given nodes (at most GraphService.MaxSetNodes), live or as of at: an overlay
    /// read (D175) that selects no node. Hidden sources are left out.
    /// </summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<GraphNodeAttrView>>> NodeAttrsAsync(IReadOnlyCollection<long> nodeIds,
        IReadOnlyCollection<string> origins,
        IReadOnlyCollection<long> orgs, DateTimeOffset? at, CancellationToken ct)
    {
        throw new NotSupportedException("this graph store reads no attribute rows by node");
    }

    /// <summary>
    /// Session-summary nodes of orgs with their row, both of orgs, so a work section never reaches a personal scope.
    /// A row whose revision is in known comes back without its JSON.
    /// </summary>
    Task<IReadOnlyList<SessionText>> SessionTextsAsync(IReadOnlyCollection<long> orgs, int limit, CancellationToken ct,
        IReadOnlyDictionary<long, long>? known = null, bool withReferences = false)
    {
        throw new NotSupportedException("this graph store reads no session summaries");
    }

    /// <summary>A node's live attribute rows of origins in orgs, and the source paths of its live edges.</summary>
    Task<NodeSources> NodeSourcesAsync(long nodeId, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds, IReadOnlyCollection<long> orgs,
        CancellationToken ct);

    /// <summary>NodeSourcesAsync with origins narrowed to kinds.</summary>
    Task<NodeSources> NodeSourcesNarrowedAsync(long nodeId, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
        CancellationToken ct)
    {
        return Unnarrowed(originKinds) ? NodeSourcesAsync(nodeId, origins, nodeKinds, orgs, ct) : throw Narrowing;
    }

    /// <summary>The file nodes among paths whose fingerprint changed after after, with when (D169).</summary>
    Task<IReadOnlyDictionary<string, DateTimeOffset>> SourcesChangedAsync(IReadOnlyCollection<string> paths,
        IReadOnlyCollection<long> orgs, DateTimeOffset after,
        CancellationToken ct);

    /// <summary>
    ///     How many source files of origins' live slots changed after after, counted in the store (D169).
    /// </summary>
    Task<int> SlotSourcesChangedAsync(IReadOnlyCollection<string> origins, IReadOnlyCollection<long> orgs,
        DateTimeOffset after, CancellationToken ct);

    /// <summary>
    /// FindNodesAsync by pages, at most 10 a group. HasMore: the read stopped at the limit, or at the page cap after
    /// admitting a match; refused rows never set it. keys filters card and file nodes before the limit.
    /// </summary>
    Task<NodeMatchPage> FindNodesPageAsync(string text, int limit, IReadOnlyCollection<long> orgs, AdmitNodes admit,
        CancellationToken ct,
        string? kind = null, NodeKeyFilter? keys = null);

    /// <summary>
    /// The explorer's walk: a direction per kind, to depth 4 and 1,000 nodes; scope and admit apply before the limit.
    /// </summary>
    Task<WalkSet> WalkAsync(WalkQuery q, CancellationToken ct);

    /// <summary>
    /// A reader that leaves out every edge and attribute row parsed from hiddenSources (compared ignoring case) before
    /// anything is walked, counted, capped or paged: the site's view of a scope.
    /// </summary>
    IGraphService WithoutSources(IReadOnlyCollection<string> hiddenSources)
    {
        throw new NotSupportedException("this graph store cannot leave out edges by their source");
    }

    /// <summary>
    /// Live edges among nodeIds (at most 1,001) in orgs: firstIds first, then by id, at most 4,000; ids out of scope
    /// or refused are ignored.
    /// </summary>
    Task<EdgePage> EdgesAmongAsync(IReadOnlyCollection<long> nodeIds, IReadOnlyList<string>? kinds,
        IReadOnlyCollection<long> orgs,
        IReadOnlyCollection<long> firstIds, int limit, CancellationToken ct, AdmitNodes? admit = null);

    /// <summary>
    /// At most 3 paths sharing no middle node or step (D158), shortest first, at most 6 steps either direction,
    /// plus the
    /// other edges among their nodes. Scope and admit apply at every step; a refused end "does not exist".
    /// </summary>
    Task<GraphPathSet> PathsAsync(NodeRef from, NodeRef to, IReadOnlyCollection<long> orgs, CancellationToken ct,
        int maxSteps = 6, int maxPaths = 3,
        AdmitNodes? admit = null);

    /// <summary>
    /// A node's live edges by id after afterEdgeId, at most 200, with total and count per kind. The far end must be in
    /// scope (an edge's organisation does not vouch for it, D153). All filters apply inside the keyset read.
    /// </summary>
    Task<NodeEdgePage> NodeEdgesAsync(NodeRef node, IReadOnlyCollection<long> orgs, long? afterEdgeId, int limit,
        CancellationToken ct,
        AdmitNodes? admit = null, IReadOnlyCollection<string>? admitKinds = null,
        IReadOnlyCollection<string>? origins = null,
        IReadOnlyCollection<string>? otherKinds = null);

    /// <summary>NodeEdgesAsync with origins narrowed to kinds.</summary>
    Task<NodeEdgePage> NodeEdgesNarrowedAsync(NodeRef node, IReadOnlyCollection<long> orgs, long? afterEdgeId,
        int limit, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? otherKinds, IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds,
        CancellationToken ct, AdmitNodes? admit = null,
        IReadOnlyCollection<string>? admitKinds = null)
    {
        return Unnarrowed(originKinds)
            ? NodeEdgesAsync(node, orgs, afterEdgeId, limit, ct, admit, admitKinds, origins, otherKinds)
            : throw Narrowing;
    }

    /// <summary>
    /// WalkAsync over the state at at (D154). Organisation and admit are today's, since organisations only get
    /// stricter; labels and fingerprints of then show only to a scope that saw the organisation of then.
    /// </summary>
    Task<WalkSet> WalkAsOfAsync(WalkQuery q, DateTimeOffset at, CancellationToken ct)
    {
        throw new NotSupportedException("this graph store cannot read the past");
    }

    /// <summary>EdgesAmongAsync as of at, scoped by each edge's current organisation.</summary>
    Task<EdgePage> EdgesAmongAsOfAsync(IReadOnlyCollection<long> nodeIds, IReadOnlyList<string>? kinds,
        IReadOnlyCollection<long> orgs,
        IReadOnlyCollection<long> firstIds, int limit, DateTimeOffset at, CancellationToken ct)
    {
        throw new NotSupportedException("this graph store cannot read the past");
    }

    /// <summary>
    /// The instants the nodes or the edges between them changed, at most 20 each way. With shownNodes a node's own
    /// rows count only for those and from the first edge reaching them, so every instant changes what is drawn.
    /// </summary>
    Task<ChangeInstants> ChangeInstantsAsync(IReadOnlyCollection<long> nodeIds, IReadOnlyCollection<long> orgs,
        DateTimeOffset at, int limit,
        CancellationToken ct, IReadOnlyCollection<long>? shownNodes = null, long? start = null)
    {
        throw new NotSupportedException("this graph store cannot read the past");
    }

    /// <summary>EdgesToAsync as of at, each edge with its ends as they are now.</summary>
    Task<IReadOnlyList<CitingEdge>> EdgesToAsOfAsync(IReadOnlyList<NodeRef> targets, string kind, DateTimeOffset at,
        CancellationToken ct)
    {
        throw new NotSupportedException("this graph store cannot read the past");
    }

    /// <summary>
    /// The nodes one hop over kind edges, each once, at most 200 by key then kind, the rest counted. Nodes and edges
    /// outside orgs or refused by admit do not exist: not returned, counted or walked through. The other bounded reads
    /// share these rules.
    /// </summary>
    Task<NodePage> AdjacentAsync(long nodeId, string kind, bool outgoing, IReadOnlyCollection<long> orgs, int limit,
        CancellationToken ct,
        AdmitNodes? admit = null);

    /// <summary>AdjacentAsync over neighbours of one node kind; the limit and total apply to them alone.</summary>
    Task<NodePage> AdjacentOfKindAsync(long nodeId, string kind, bool outgoing, string nodeKind,
        IReadOnlyCollection<long> orgs, int limit, CancellationToken ct,
        AdmitNodes? admit = null)
    {
        throw new NotSupportedException("this graph store cannot ask the neighbours of one kind");
    }

    /// <summary>
    ///     One level of a walk: nodes reached from from (at most 200) not in seen (at most 401), each with its smallest
    ///     edge's source.
    /// </summary>
    Task<NodeStep> StepAsync(IReadOnlyCollection<long> from, string kind, IReadOnlyCollection<long> seen,
        IReadOnlyCollection<long> orgs, int limit,
        CancellationToken ct, AdmitNodes? admit = null);

    /// <summary>
    /// The targetKind nodes files cite, each with its citing file count: most cited first, then shorter key, then key.
    /// Grouped and cut in the store.
    /// </summary>
    Task<CitationPage> CitationsAsync(FileSet files, string targetKind, IReadOnlyCollection<long> orgs, int limit,
        CancellationToken ct,
        AdmitNodes? admit = null);

    /// <summary>
    ///     Every live node of kinds that a live cites edge points at: what a full index run fingerprints (D95).
    /// </summary>
    Task<IReadOnlyList<NodeView>> CitedNodesAsync(IReadOnlyList<string> kinds, CancellationToken ct);

    /// <summary>
    ///     The live cited nodes among among: what a watcher batch fingerprints; ignoreCase is ASCII only.
    /// </summary>
    Task<IReadOnlyList<NodeView>> CitedNodesAsync(IReadOnlyList<NodeRef> among, bool ignoreCase, CancellationToken ct);

    /// <summary>Every live node of kind, by id.</summary>
    Task<IReadOnlyList<NodeView>> NodesOfKindAsync(string kind, CancellationToken ct);

    /// <summary>
    ///     The newest live nodes of kind in orgs, at most limit, by id downwards; belowId is the last id of the page
    ///     before. Filtered, ordered and cut in the store.
    /// </summary>
    Task<IReadOnlyList<NodeView>> NewestNodesAsync(string kind, IReadOnlyCollection<long> orgs, long? belowId,
        int limit, CancellationToken ct);

    /// <summary>
    /// Live edges of kind whose FingerprintSeen no longer matches the target (D95), by edge id. It compares stored
    /// values
    /// only, so a run that failed after fingerprinting is repaired by the next query.
    /// </summary>
    Task<IReadOnlyList<CitingEdge>> DriftedEdgesAsync(string kind, CancellationToken ct);

    /// <summary>
    /// Sets FingerprintSeen to what the caller compared; an edge changed since it was read is left alone.
    /// Returns how many changed.
    /// </summary>
    Task<int> RecordSeenAsync(IReadOnlyList<CitingEdge> compared, ChangeContext ctx, CancellationToken ct);

    /// <summary>
    ///     The live parsed slots under a directory, attributes-only ones included: checked for files that vanished
    ///     unwatched.
    /// </summary>
    Task<IReadOnlyList<ParsedSource>> ParsedSourcesAsync(string under, CancellationToken ct);

    /// <summary>
    /// The live slots of origins wherever their files lie, with edge and attribute row counts, for a writer that owns
    /// those origins. A store that cannot answer throws.
    /// </summary>
    Task<IReadOnlyList<ParsedSlot>> ParsedSourcesOfAsync(IReadOnlyCollection<string> origins, CancellationToken ct)
    {
        throw new NotSupportedException("this graph store cannot list the sources of an origin");
    }

    /// <summary>
    /// A stamp per slot (origin|source path) that any writer's change to its edges or attribute rows changes,
    /// FingerprintSeen excepted. Null: the store cannot tell, and the caller must not cache.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>?> SlotStampsAsync(string under, CancellationToken ct)
    {
        return Task.FromResult<IReadOnlyDictionary<string, string>?>(null);
    }

    /// <summary>
    ///     An agent's semantic link (D36): kind relates, references or implements; an identical live link returns its
    ///     id.
    /// </summary>
    Task<long> LinkAsync(NodeRef from, string kind, NodeRef to, ChangeContext ctx, CancellationToken ct);

    /// <summary>Edges added or removed by hand whose ends admit admits, newest first, at most 100.</summary>
    Task<HandEdgeActivityPage> HandEdgeActivityAsync(IReadOnlyCollection<long> orgs, AdmitNodes? admit, long? beforeSeq,
        int limit, CancellationToken ct);

    Task UnlinkAsync(long edgeId, ChangeContext ctx, CancellationToken ct);
}
