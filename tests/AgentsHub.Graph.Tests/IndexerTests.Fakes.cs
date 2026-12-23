using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;

namespace AgentsHub.Graph.Tests;

public sealed partial class IndexerTests
{
    private sealed class Throwing : IGraphParser
    {
        public string Name => "throws";

        public bool Accepts(string path)
        {
            return path.EndsWith("bad.md", StringComparison.Ordinal);
        }

        public ParseResult Parse(ParseInput input)
        {
            throw new FormatException("cannot read this");
        }
    }

    private sealed class Observer : IFingerprintObserver
    {
        public List<IReadOnlyList<CitingEdge>> Calls { get; } = [];
        public int ThrowTimes { get; set; }

        public Task<DriftOutcome> EdgesDriftedAsync(IReadOnlyList<CitingEdge> drifted, ChangeContext ctx,
            CancellationToken ct)
        {
            Calls.Add(drifted);
            if (ThrowTimes-- > 0)
                throw new InvalidOperationException("observer down");
            return Task.FromResult(new DriftOutcome(0, []));
        }
    }

    /// <summary>An edge of an unknown kind (refused by the store) for <c>refused.md</c>, a labelled node for every file.</summary>
    private sealed class Opinions : IGraphParser
    {
        public string Name => "opinions";

        public bool Accepts(string path)
        {
            return path.EndsWith(".md", StringComparison.Ordinal);
        }

        public ParseResult Parse(ParseInput input)
        {
            var file = new NodeRef(NodeKinds.File, input.Path);
            var target = new NodeRef(NodeKinds.CardRef, "labelled");
            return new ParseResult([new NodeDraft(target, "A label", true)],
            [
                new EdgeDraft(file,
                    input.Path.EndsWith("refused.md", StringComparison.Ordinal) ? "no-such-kind" : EdgeKinds.LinksTo,
                    target)
            ]);
        }
    }

    /// <summary>Its first parse starts the <see cref="During" /> runs and reads <see cref="Witness" /> while still running.</summary>
    private sealed class Reentrant : IGraphParser
    {
        private readonly Lock _gate = new();
        private int _now;
        public Func<Task[]>? During { get; set; }
        public Func<int> Witness { get; set; } = () => 0;
        public Task[] Started { get; private set; } = [];
        public int WitnessedDuringParse { get; private set; }
        public int Max { get; private set; }
        public string Name => "reentrant";

        public bool Accepts(string path)
        {
            return true;
        }

        public ParseResult Parse(ParseInput input)
        {
            var n = Interlocked.Increment(ref _now);
            lock (_gate)
            {
                Max = Math.Max(Max, n);
            }

            if (During is { } start)
            {
                During = null;
                Started = start();
                WitnessedDuringParse = Witness();
            }

            Interlocked.Decrement(ref _now);
            return ParseResult.Empty;
        }
    }

    /// <summary>Counts how often a run reads the list, the first thing it does past the gate.</summary>
    private sealed class WatchedRoots(IndexRoot root) : IReadOnlyList<IndexRoot>
    {
        private int _reads;
        public int Reads => Volatile.Read(ref _reads);
        public int Count => 1;

        public IndexRoot this[int index] => index == 0 ? root : throw new ArgumentOutOfRangeException(nameof(index));

        public IEnumerator<IndexRoot> GetEnumerator()
        {
            Interlocked.Increment(ref _reads);
            yield return root;
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    private sealed class NoCommits : ICommitProbe
    {
        public Task<bool> ExistsAsync(string repoPath, string hash, CancellationToken ct)
        {
            return Task.FromResult(false);
        }
    }

    private sealed class Scripted : ISourceProber
    {
        public SourceProbe Answer { get; set; } = SourceProbe.Gone;
        public IReadOnlyList<string> Kinds { get; } = [NodeKinds.File];

        public Task<string?> FingerprintAsync(NodeRef source, CancellationToken ct)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<SourceProbe>> ProbeAsync(IReadOnlyList<ProbeRequest> sources, CancellationToken ct)
        {
            return Task.FromResult<IReadOnlyList<SourceProbe>>([.. sources.Select(_ => Answer)]);
        }
    }

    /// <summary>Counts the writing calls.</summary>
    private sealed class CountingGraph(IGraphService inner) : IGraphService
    {
        public int Writes { get; private set; }

        public Task<IReadOnlyList<long>> UpsertNodesAsync(long orgId, IReadOnlyList<NodeDraft> nodes, ChangeContext ctx,
            CancellationToken ct)
        {
            return W(inner.UpsertNodesAsync(orgId, nodes, ctx, ct));
        }

        public Task<int> PlaceNodesAsync(long orgId, IReadOnlyList<NodeRef> nodes, string origin, ChangeContext ctx,
            CancellationToken ct)
        {
            return W(inner.PlaceNodesAsync(orgId, nodes, origin, ctx, ct));
        }

        public Task<EdgeDiff> ReplaceEdgesAsync(long orgId, string origin, string sourcePath,
            IReadOnlyList<EdgeDraft> edges, ChangeContext ctx, CancellationToken ct,
            IReadOnlyList<NodeDraft>? nodes = null)
        {
            return W(inner.ReplaceEdgesAsync(orgId, origin, sourcePath, edges, ctx, ct, nodes));
        }

        public Task<EdgeDiff> ReplaceEdgesAsync(long orgId, string origin, string sourcePath,
            IReadOnlyList<EdgeDraft> edges, IReadOnlyList<NodeDraft>? nodes,
            IReadOnlyList<NodeAttrDraft>? attrs, ChangeContext ctx, CancellationToken ct)
        {
            return W(inner.ReplaceEdgesAsync(orgId, origin, sourcePath, edges, nodes, attrs, ctx, ct));
        }

        public Task<IReadOnlyList<EdgeDiff>> ReplaceEdgesManyAsync(IReadOnlyList<EdgeSlot> slots, ChangeContext ctx,
            CancellationToken ct)
        {
            return W(inner.ReplaceEdgesManyAsync(slots, ctx, ct));
        }

        public Task<bool> SetFingerprintAsync(NodeRef node, string? fingerprint, ChangeContext ctx,
            CancellationToken ct)
        {
            return W(inner.SetFingerprintAsync(node, fingerprint, ctx, ct));
        }

        public Task<int> RecordSeenAsync(IReadOnlyList<CitingEdge> compared, ChangeContext ctx, CancellationToken ct)
        {
            return W(inner.RecordSeenAsync(compared, ctx, ct));
        }

        public Task<long> LinkAsync(NodeRef from, string kind, NodeRef to, ChangeContext ctx, CancellationToken ct)
        {
            return W(inner.LinkAsync(from, kind, to, ctx, ct));
        }

        public Task<HandEdgeActivityPage> HandEdgeActivityAsync(IReadOnlyCollection<long> orgs, AdmitNodes? admit,
            long? beforeSeq, int limit, CancellationToken ct)
        {
            return inner.HandEdgeActivityAsync(orgs, admit, beforeSeq, limit, ct);
        }

        public Task UnlinkAsync(long edgeId, ChangeContext ctx, CancellationToken ct)
        {
            return W(inner.UnlinkAsync(edgeId, ctx, ct));
        }

        public Task<NodeView?> NodeAsync(NodeRef node, CancellationToken ct)
        {
            return inner.NodeAsync(node, ct);
        }

        public Task<IReadOnlyList<NeighborView>> NeighborsAsync(NodeRef start, int hops,
            IReadOnlyList<string>? edgeKinds, int limit, CancellationToken ct,
            WalkDirection direction = WalkDirection.Both, IReadOnlyCollection<long>? orgs = null,
            AdmitNodes? admit = null)
        {
            return inner.NeighborsAsync(start, hops, edgeKinds, limit, ct, direction, orgs, admit);
        }

        public Task<IReadOnlyList<NeighborView>> NeighborsOfAnyAsync(IReadOnlyList<NodeRef> starts, int hops,
            IReadOnlyList<string> edgeKinds, int limit, CancellationToken ct)
        {
            return inner.NeighborsOfAnyAsync(starts, hops, edgeKinds, limit, ct);
        }

        public Task<IReadOnlyList<CitingEdge>> EdgesToAsync(IReadOnlyList<NodeRef> targets, string kind,
            CancellationToken ct)
        {
            return inner.EdgesToAsync(targets, kind, ct);
        }

        public Task<IReadOnlyList<NodeMatch>> FindNodesAsync(string text, int limit, IReadOnlyCollection<long> orgs,
            CancellationToken ct, string? kind = null,
            AdmitNodes? admit = null, IReadOnlyCollection<string>? origins = null,
            IReadOnlyCollection<string>? nodeKinds = null)
        {
            return inner.FindNodesAsync(text, limit, orgs, ct, kind, admit, origins, nodeKinds);
        }

        public Task<WalkSet> WalkAsync(WalkQuery q, CancellationToken ct)
        {
            return inner.WalkAsync(q, ct);
        }

        public Task<NodeMatchPage> FindNodesPageAsync(string text, int limit, IReadOnlyCollection<long> orgs,
            AdmitNodes admit, CancellationToken ct,
            string? kind = null, NodeKeyFilter? keys = null)
        {
            return inner.FindNodesPageAsync(text, limit, orgs, admit, ct, kind, keys);
        }

        public Task<EdgePage> EdgesAmongAsync(IReadOnlyCollection<long> nodeIds, IReadOnlyList<string>? kinds,
            IReadOnlyCollection<long> orgs,
            IReadOnlyCollection<long> firstIds, int limit, CancellationToken ct, AdmitNodes? admit = null)
        {
            return inner.EdgesAmongAsync(nodeIds, kinds, orgs, firstIds, limit, ct, admit);
        }

        public Task<GraphPathSet> PathsAsync(NodeRef from, NodeRef to, IReadOnlyCollection<long> orgs,
            CancellationToken ct, int maxSteps = 6, int maxPaths = 3,
            AdmitNodes? admit = null)
        {
            return inner.PathsAsync(from, to, orgs, ct, maxSteps, maxPaths, admit);
        }

        public Task<NodeEdgePage> NodeEdgesAsync(NodeRef node, IReadOnlyCollection<long> orgs, long? afterEdgeId,
            int limit, CancellationToken ct,
            AdmitNodes? admit = null, IReadOnlyCollection<string>? admitKinds = null,
            IReadOnlyCollection<string>? origins = null,
            IReadOnlyCollection<string>? otherKinds = null)
        {
            return inner.NodeEdgesAsync(node, orgs, afterEdgeId, limit, ct, admit, admitKinds, origins, otherKinds);
        }

        public Task<int> CountNodesAsync(string text, IReadOnlyCollection<string>? origins,
            IReadOnlyCollection<string>? nodeKinds, IReadOnlyCollection<long> orgs,
            AdmitNodes? admit, CancellationToken ct)
        {
            return inner.CountNodesAsync(text, origins, nodeKinds, orgs, admit, ct);
        }

        public Task<ParsedSet> ParsedSetAsync(IReadOnlyCollection<string> origins,
            IReadOnlyCollection<string>? nodeKinds, IReadOnlyCollection<long> orgs, int nodeLimit,
            int edgeLimit, CancellationToken ct, AdmitNodes? admit = null, IReadOnlyList<SetField>? keep = null)
        {
            return inner.ParsedSetAsync(origins, nodeKinds, orgs, nodeLimit, edgeLimit, ct, admit, keep);
        }

        public Task<ParsedSetCounts> ParsedSetCountsAsync(IReadOnlyCollection<string> origins,
            IReadOnlyCollection<string>? nodeKinds, IReadOnlyCollection<long> orgs,
            int nodeLimit, int edgeLimit, IReadOnlyList<SetField> fields, CancellationToken ct,
            AdmitNodes? admit = null)
        {
            return inner.ParsedSetCountsAsync(origins, nodeKinds, orgs, nodeLimit, edgeLimit, fields, ct, admit);
        }

        public Task<NodeSources> NodeSourcesAsync(long nodeId, IReadOnlyCollection<string> origins,
            IReadOnlyCollection<string>? nodeKinds, IReadOnlyCollection<long> orgs,
            CancellationToken ct)
        {
            return inner.NodeSourcesAsync(nodeId, origins, nodeKinds, orgs, ct);
        }

        public Task<ParsedSet> ParsedSetNarrowedAsync(IReadOnlyCollection<string> origins,
            IReadOnlyCollection<string>? nodeKinds,
            IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
            int nodeLimit, int edgeLimit, CancellationToken ct,
            AdmitNodes? admit = null, IReadOnlyList<SetField>? keep = null)
        {
            return inner.ParsedSetNarrowedAsync(origins, nodeKinds, originKinds, orgs, nodeLimit, edgeLimit, ct, admit,
                keep);
        }

        public Task<ParsedSetCounts> ParsedSetCountsNarrowedAsync(IReadOnlyCollection<string> origins,
            IReadOnlyCollection<string>? nodeKinds,
            IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
            int nodeLimit, int edgeLimit, IReadOnlyList<SetField> fields,
            CancellationToken ct, AdmitNodes? admit = null)
        {
            return inner.ParsedSetCountsNarrowedAsync(origins, nodeKinds, originKinds, orgs, nodeLimit, edgeLimit,
                fields, ct, admit);
        }

        public Task<NodeSources> NodeSourcesNarrowedAsync(long nodeId, IReadOnlyCollection<string> origins,
            IReadOnlyCollection<string>? nodeKinds,
            IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
            CancellationToken ct)
        {
            return inner.NodeSourcesNarrowedAsync(nodeId, origins, nodeKinds, originKinds, orgs, ct);
        }

        public Task<IReadOnlyList<NodeMatch>> FindNodesNarrowedAsync(string text, int limit,
            IReadOnlyCollection<long> orgs, IReadOnlyCollection<string> origins,
            IReadOnlyCollection<string>? nodeKinds, IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds,
            CancellationToken ct, string? kind = null,
            AdmitNodes? admit = null)
        {
            return inner.FindNodesNarrowedAsync(text, limit, orgs, origins, nodeKinds, originKinds, ct, kind, admit);
        }

        public Task<int> CountNodesNarrowedAsync(string text, IReadOnlyCollection<string> origins,
            IReadOnlyCollection<string>? nodeKinds,
            IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
            AdmitNodes? admit, CancellationToken ct)
        {
            return inner.CountNodesNarrowedAsync(text, origins, nodeKinds, originKinds, orgs, admit, ct);
        }

        public Task<NodeEdgePage> NodeEdgesNarrowedAsync(NodeRef node, IReadOnlyCollection<long> orgs,
            long? afterEdgeId, int limit, IReadOnlyCollection<string> origins,
            IReadOnlyCollection<string>? otherKinds, IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds,
            CancellationToken ct, AdmitNodes? admit = null,
            IReadOnlyCollection<string>? admitKinds = null)
        {
            return inner.NodeEdgesNarrowedAsync(node, orgs, afterEdgeId, limit, origins, otherKinds, originKinds, ct,
                admit, admitKinds);
        }

        public Task<IReadOnlyDictionary<string, DateTimeOffset>> SourcesChangedAsync(IReadOnlyCollection<string> paths,
            IReadOnlyCollection<long> orgs, DateTimeOffset after,
            CancellationToken ct)
        {
            return inner.SourcesChangedAsync(paths, orgs, after, ct);
        }

        public Task<int> SlotSourcesChangedAsync(IReadOnlyCollection<string> origins, IReadOnlyCollection<long> orgs,
            DateTimeOffset after, CancellationToken ct)
        {
            return inner.SlotSourcesChangedAsync(origins, orgs, after, ct);
        }

        public Task<NodePage> AdjacentAsync(long nodeId, string kind, bool outgoing, IReadOnlyCollection<long> orgs,
            int limit, CancellationToken ct, AdmitNodes? admit = null)
        {
            return inner.AdjacentAsync(nodeId, kind, outgoing, orgs, limit, ct, admit);
        }

        public Task<NodeStep> StepAsync(IReadOnlyCollection<long> from, string kind, IReadOnlyCollection<long> seen,
            IReadOnlyCollection<long> orgs, int limit, CancellationToken ct, AdmitNodes? admit = null)
        {
            return inner.StepAsync(from, kind, seen, orgs, limit, ct, admit);
        }

        public Task<CitationPage> CitationsAsync(FileSet files, string targetKind, IReadOnlyCollection<long> orgs,
            int limit, CancellationToken ct, AdmitNodes? admit = null)
        {
            return inner.CitationsAsync(files, targetKind, orgs, limit, ct, admit);
        }

        public Task<IReadOnlyList<NodeView>> CitedNodesAsync(IReadOnlyList<string> kinds, CancellationToken ct)
        {
            return inner.CitedNodesAsync(kinds, ct);
        }

        public Task<IReadOnlyList<NodeView>> CitedNodesAsync(IReadOnlyList<NodeRef> among, bool ignoreCase,
            CancellationToken ct)
        {
            return inner.CitedNodesAsync(among, ignoreCase, ct);
        }

        public Task<IReadOnlyList<NodeView>> NodesOfKindAsync(string kind, CancellationToken ct)
        {
            return inner.NodesOfKindAsync(kind, ct);
        }

        public Task<IReadOnlyList<NodeView>> NewestNodesAsync(string kind, IReadOnlyCollection<long> orgs,
            long? belowId, int limit, CancellationToken ct)
        {
            return inner.NewestNodesAsync(kind, orgs, belowId, limit, ct);
        }

        public Task<IReadOnlyList<CitingEdge>> DriftedEdgesAsync(string kind, CancellationToken ct)
        {
            return inner.DriftedEdgesAsync(kind, ct);
        }

        public Task<IReadOnlyList<ParsedSource>> ParsedSourcesAsync(string under, CancellationToken ct)
        {
            return inner.ParsedSourcesAsync(under, ct);
        }

        public Task<IReadOnlyDictionary<string, string>?> SlotStampsAsync(string under, CancellationToken ct)
        {
            return inner.SlotStampsAsync(under, ct);
        }

        private T W<T>(T call)
        {
            Writes++;
            return call;
        }
    }

    /// <summary>Cancels the run's token while the snapshot is taken.</summary>
    private sealed class CancellingSnapshot(CancellationTokenSource stop) : IParserSnapshot
    {
        public int Taken { get; private set; }

        public string Name => "cancelling";

        public bool IsRead => false;

        public bool Covers(string path)
        {
            return true;
        }

        public IReadOnlyList<string> Refresh()
        {
            Taken++;
            stop.Cancel();
            return [];
        }
    }

    private sealed class Recording : IIndexer
    {
        public List<IndexRequest> Requests { get; } = [];

        public Task<IndexRun> IndexAsync(IndexRequest request, ChangeContext ctx, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(new IndexRun(0, 0, 0, [], []));
        }
    }
}
