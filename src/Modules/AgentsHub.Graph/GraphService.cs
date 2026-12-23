using System.Globalization;
using System.Reflection;
using System.Text;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

/// <summary>
/// The graph store. Every write goes through HubWriter and the change log; nothing is deleted (IsRemoved).
/// </summary>
public sealed partial class GraphService : IGraphService
{
    private const string AgentOrigin = "agent";
    private const string ParserOrigin = "parser:";
    private const int MaxHops = 3;
    private const int MaxLimit = 200;
    private const int MaxWalk = 2 * MaxLimit + 1;

    private static readonly IReadOnlySet<string> NodeKindNames = NodeKinds.All;
    private static readonly HashSet<string> EdgeKindNames = Names(typeof(EdgeKinds));

    private static readonly HashSet<string> AgentKinds =
        [EdgeKinds.Relates, EdgeKinds.References, EdgeKinds.Implements];

    private static readonly string EdgeEntity = typeof(GraphEdge).GetCustomAttribute<LogEntityAttribute>()!.Name;
    private readonly HubReader _reader;
    private readonly IUbtService _ubt;

    private readonly HubWriter _writer;

    public GraphService(HubWriter writer, HubReader reader, IUbtService ubt)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
        _reader = reader;
        _ubt = ubt;
        writer.Register<GraphDbContext>(o => new GraphDbContext(o));
    }

    public async Task<IReadOnlyList<long>> UpsertNodesAsync(long orgId, IReadOnlyList<NodeDraft> nodes,
        ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        foreach (var n in nodes)
            ValidNode(n.Ref);
        var work = await WorkOrgsAsync(orgId, ct).ConfigureAwait(false);
        return await WriteAsync<IReadOnlyList<long>>(ctx, async (db, _, c) =>
        {
            var byRef = await UpsertAsync(db, orgId, nodes, work, true, c).ConfigureAwait(false);
            return [.. nodes.Select(n => byRef[n.Ref].Id)];
        }, ct).ConfigureAwait(false);
    }

    public Task<bool> SetFingerprintAsync(NodeRef node, string? fingerprint, ChangeContext ctx, CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var n = await NodeOrThrowAsync(db, node, c).ConfigureAwait(false);
            if (string.Equals(n.Fingerprint, fingerprint, StringComparison.Ordinal))
                return false;
            (n.Fingerprint, n.FingerprintAt) = (fingerprint, now);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return true;
        }, ct);
    }

    public Task<NodeView?> NodeAsync(NodeRef node, CancellationToken ct)
    {
        return ReadAsync(async (db, c) =>
        {
            var n = await FindAsync(db, node, c).ConfigureAwait(false);
            return n is null ? null : View(n);
        }, ct);
    }

    public Task<IReadOnlyList<ParsedSource>> ParsedSourcesAsync(string under, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(under);
        var prefix = under.TrimEnd('/') + "/";
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return ReadAsync<IReadOnlyList<ParsedSource>>(async (db, c) =>
        {
            // SQLite LIKE ignores ASCII case: a superset, narrowed below with the platform's comparison
            var like = Like(prefix) + "%";
            var rows = await db.Edges.Where(e =>
                    !e.IsRemoved && EF.Functions.Like(e.Origin, ParserOrigin + "%") && e.SourcePath != null
                    && EF.Functions.Like(e.SourcePath, like, "\\"))
                .Select(e => new { e.Origin, e.SourcePath }).Distinct().ToListAsync(c).ConfigureAwait(false);
            // a slot may hold attribute rows and no edge: still a parsed source, or it would never be dropped
            var attrs = await db.NodeAttrs.Where(a =>
                    !a.IsRemoved && EF.Functions.Like(a.Origin, ParserOrigin + "%") &&
                    EF.Functions.Like(a.SourcePath, like, "\\"))
                .Select(a => new { a.Origin, a.SourcePath }).Distinct().ToListAsync(c).ConfigureAwait(false);
            return
            [
                .. rows.Select(r => new ParsedSource(r.Origin, r.SourcePath!))
                    .Concat(attrs.Select(a => new ParsedSource(a.Origin, a.SourcePath)))
                    .Where(r => r.SourcePath.StartsWith(prefix, comparison)).Distinct()
                    .OrderBy(r => r.SourcePath, StringComparer.Ordinal).ThenBy(r => r.Origin, StringComparer.Ordinal)
            ];
        }, ct);
    }

    public async Task<IReadOnlyList<ParsedSlot>> ParsedSourcesOfAsync(IReadOnlyCollection<string> origins,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(origins);
        var wanted = origins.ToList();
        var work = (await _ubt.OrgsAsync(ct).ConfigureAwait(false)).Where(o => o.DataClass == DataClass.Work)
            .Select(o => o.Id).ToHashSet();
        return await ReadAsync<IReadOnlyList<ParsedSlot>>(async (db, c) =>
        {
            var rows = await db.Edges.Where(e => !e.IsRemoved && e.SourcePath != null && wanted.Contains(e.Origin))
                .GroupBy(e => new { e.Origin, e.SourcePath, e.OrgId }).Select(g =>
                    new { g.Key.Origin, SourcePath = g.Key.SourcePath!, g.Key.OrgId, Count = g.Count() })
                .ToListAsync(c).ConfigureAwait(false);
            var attrs = await db.NodeAttrs.Where(a => !a.IsRemoved && wanted.Contains(a.Origin))
                .GroupBy(a => new { a.Origin, a.SourcePath, a.OrgId }).Select(g =>
                    new { g.Key.Origin, g.Key.SourcePath, g.Key.OrgId, Count = g.Count() })
                .ToListAsync(c).ConfigureAwait(false);
            // a slot's organisation is the strictest among its live edges and attribute rows
            var slots = new Dictionary<(string Origin, string SourcePath), ParsedSlot>();
            foreach (var (origin, path, org, edges, said) in rows.Select(r =>
                             (r.Origin, Path: r.SourcePath, Org: r.OrgId, Edges: r.Count, Attrs: 0))
                         .Concat(attrs.Select(a =>
                             (a.Origin, Path: a.SourcePath, Org: a.OrgId, Edges: 0, Attrs: a.Count))))
            {
                var slot = slots.TryGetValue((origin, path), out var known)
                    ? known
                    : new ParsedSlot(origin, path, 0) { OrgId = org };
                slots[(origin, path)] = slot with
                {
                    Edges = slot.Edges + edges,
                    Attrs = slot.Attrs + said,
                    OrgId = SlotOrgOf(org, slot.OrgId, work)
                };
            }

            return
            [
                .. slots.Values.OrderBy(r => r.SourcePath, StringComparer.Ordinal)
                    .ThenBy(r => r.Origin, StringComparer.Ordinal)
            ];
        }, ct).ConfigureAwait(false);
    }

    public Task<IReadOnlyDictionary<string, string>?> SlotStampsAsync(string under, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(under);
        var prefix = under.TrimEnd('/') + "/";
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return ReadAsync<IReadOnlyDictionary<string, string>?>(async (db, c) =>
        {
            var like = prefix.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal) + "%";
            var rows = await db.Edges.Where(e =>
                    !e.IsRemoved && EF.Functions.Like(e.Origin, ParserOrigin + "%") && e.SourcePath != null
                    && EF.Functions.Like(e.SourcePath, like, "\\"))
                .Select(e => new GraphEdge
                {
                    Id = e.Id, Origin = e.Origin, SourcePath = e.SourcePath, Confidence = e.Confidence, Line = e.Line,
                    Attrs = e.Attrs
                })
                .ToListAsync(c).ConfigureAwait(false);
            var attrs = await db.NodeAttrs.Where(a =>
                    !a.IsRemoved && EF.Functions.Like(a.Origin, ParserOrigin + "%") &&
                    EF.Functions.Like(a.SourcePath, like, "\\"))
                .Select(a => new AttrStamp(a.Id, a.Revision, a.Origin, a.SourcePath)).ToListAsync(c)
                .ConfigureAwait(false);
            var edges = rows.Where(r => r.SourcePath!.StartsWith(prefix, comparison))
                .ToLookup(r => r.Origin + "|" + r.SourcePath, PathKeys.Comparer);
            var said = attrs.Where(a => a.SourcePath.StartsWith(prefix, comparison))
                .ToLookup(a => a.Origin + "|" + a.SourcePath, PathKeys.Comparer);
            // an attributes-only slot has a stamp too: never null here
            return edges.Select(g => g.Key).Concat(said.Select(g => g.Key)).Distinct(PathKeys.Comparer)
                .ToDictionary(slot => slot, slot => Stamp([.. edges[slot]], [.. said[slot]])!, PathKeys.Comparer);
        }, ct);
    }

    public async Task<long> LinkAsync(NodeRef from, string kind, NodeRef to, ChangeContext ctx, CancellationToken ct)
    {
        ValidNode(from);
        ValidNode(to);
        ValidEdge(kind, 1);
        if (!AgentKinds.Contains(kind))
            throw new RefusedException(
                $"an agent links with {string.Join(", ", AgentKinds.Order(StringComparer.Ordinal))}; '{kind}' edges come from parsers");
        var orgs = await _ubt.OrgsAsync(ct).ConfigureAwait(false);
        var work = orgs.Where(o => o.DataClass == DataClass.Work).Select(o => o.Id).ToHashSet();
        return await WriteAsync(ctx, async (db, _, c) =>
        {
            var a = await NodeOrThrowAsync(db, from, c).ConfigureAwait(false);
            var b = await NodeOrThrowAsync(db, to, c).ConfigureAwait(false);
            var existing = await db.Edges.FirstOrDefaultAsync(e =>
                e.FromId == a.Id && e.ToId == b.Id && e.Kind == kind && e.Origin == AgentOrigin
                && !e.IsRemoved, c).ConfigureAwait(false);
            if (existing is not null)
                return existing.Id;
            var edge = new GraphEdge
            {
                OrgId = Stricter(a.OrgId, b.OrgId, work), FromId = a.Id, ToId = b.Id, Kind = kind, Origin = AgentOrigin,
                FingerprintSeen = b.Fingerprint
            };
            db.Edges.Add(edge);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return edge.Id;
        }, ct).ConfigureAwait(false);
    }

    public Task UnlinkAsync(long edgeId, ChangeContext ctx, CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, _, c) =>
        {
            var edge = await db.Edges.SingleOrDefaultAsync(e => e.Id == edgeId, c).ConfigureAwait(false)
                       ?? throw new NotFoundException($"{EdgeEntity} {edgeId} does not exist");
            if (!string.Equals(edge.Origin, AgentOrigin, StringComparison.Ordinal))
                throw new RefusedException(
                    $"{EdgeEntity} {edgeId} comes from {edge.Origin}: it changes with its source file");
            if (edge.IsRemoved)
                return 0;
            edge.IsRemoved = true;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 1;
        }, ct);
    }

    // the filter runs before any count or cut
    private static async Task<IQueryable<GraphNode>> AdmittedOnlyAsync(IQueryable<GraphNode> nodes, AdmitNodes? admit,
        CancellationToken ct)
    {
        if (admit is null)
            return nodes;
        var asked =
            (await nodes.Select(n => new { n.Id, n.Kind, n.Key, n.OrgId }).ToListAsync(ct).ConfigureAwait(false))
            .Select(n => new NodeView(n.Id, new NodeRef(n.Kind, n.Key), n.Key, n.OrgId, null, false)).ToList();
        var admitted = await AdmittedAsync(asked, admit, ct).ConfigureAwait(false);
        var refused = asked.Where(n => !admitted.Contains(n.Id)).Select(n => n.Id).ToList();
        return refused.Count == 0 ? nodes : nodes.Where(n => !refused.Contains(n.Id));
    }

    private static void ValidLimit(int limit)
    {
        if (limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxLimit}");
    }

    private static string Like(string text)
    {
        return text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
    }

    /// <summary>
    ///     FNV-1a over the edge's id, confidence, line and attributes: stable across runs, and a swap between two edges
    ///     changes it.
    /// </summary>
    private static ulong Mark(GraphEdge e)
    {
        var hash = 14695981039346656037UL;
        foreach (var ch in string.Create(CultureInfo.InvariantCulture, $"{e.Id}|{e.Confidence:R}|{e.Line}|{e.Attrs}"))
            hash = unchecked((hash ^ ch) * 1099511628211UL);
        return hash;
    }

    /// <summary>
    /// A slot's stamp; null for none. It covers what a slot write sets, never an edge's revision: the Indexer's own
    /// FingerprintSeen updates must not look like another writer.
    /// </summary>
    private static string? Stamp(IReadOnlyList<GraphEdge> live, IReadOnlyList<AttrStamp> attrs)
    {
        if (live.Count == 0 && attrs.Count == 0)
            return null;
        var edges = live.Count == 0
            ? "0:0:0:0"
            : string.Create(CultureInfo.InvariantCulture,
                $"{live.Count}:{live.Max(e => e.Id)}:{live.OrderBy(e => e.Id).Sum(e => e.Confidence):R}:{live.Aggregate(0UL, (sum, e) => unchecked(sum + Mark(e))):x}");
        return attrs.Count == 0
            ? edges
            : string.Create(CultureInfo.InvariantCulture,
                $"{edges}|{attrs.Count}:{attrs.Max(a => a.Id)}:{attrs.Sum(a => a.Revision)}");
    }

    private async Task<HashSet<long>> WorkOrgsAsync(long orgId, CancellationToken ct)
    {
        var orgs = await _ubt.OrgsAsync(ct).ConfigureAwait(false);
        if (orgs.All(o => o.Id != orgId))
            throw new NotFoundException($"org {orgId} does not exist");
        return orgs.Where(o => o.DataClass == DataClass.Work).Select(o => o.Id).ToHashSet();
    }

    /// <summary>A work organisation wins, then the smaller id within one class.</summary>
    private static long SlotOrgOf(long org, long slotOrg, HashSet<long> work)
    {
        if (work.Contains(org) && !work.Contains(slotOrg))
            return org;
        return work.Contains(org) == work.Contains(slotOrg) ? Math.Min(org, slotOrg) : slotOrg;
    }

    /// <summary>A work organisation wins over a personal one; the first when both are of one class.</summary>
    private static long Stricter(long a, long b, HashSet<long> work)
    {
        return !work.Contains(a) && work.Contains(b) ? b : a;
    }

    private static void ValidParserOrigin(string origin)
    {
        if (string.IsNullOrEmpty(origin) || !origin.StartsWith(ParserOrigin, StringComparison.Ordinal) ||
            origin.Length == ParserOrigin.Length)
            throw new RefusedException($"origin '{origin}' must be parser:<name>; agents link with LinkAsync");
    }

    private static void ValidNode(NodeRef r)
    {
        if (!NodeKindNames.Contains(r.Kind ?? ""))
            throw new RefusedException($"node kind '{r.Kind}' is not one of NodeKinds");
        if (string.IsNullOrWhiteSpace(r.Key))
            throw new RefusedException($"a {r.Kind} node needs a key");
    }

    private static void ValidEdge(string kind, double confidence)
    {
        if (!EdgeKindNames.Contains(kind ?? ""))
            throw new RefusedException($"edge kind '{kind}' is not one of EdgeKinds");
        if (confidence is < 0 or > 1 || double.IsNaN(confidence))
            throw new RefusedException(
                $"confidence {confidence.ToString(CultureInfo.InvariantCulture)} is outside 0..1");
    }

    private static HashSet<string> Names(Type kinds)
    {
        return
        [
            .. kinds.GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral)
                .Select(f => (string)f.GetRawConstantValue()!)
        ];
    }

    private static async Task<GraphNode> NodeOrThrowAsync(GraphDbContext db, NodeRef r, CancellationToken ct)
    {
        return await FindAsync(db, r, ct).ConfigureAwait(false) ??
               throw new NotFoundException($"node {r} does not exist");
    }

    // a path key is also found under another casing where paths ignore case, the oldest first
    private static async Task<GraphNode?> FindAsync(GraphDbContext db, NodeRef r, CancellationToken ct)
    {
        var exact = await db.Nodes.SingleOrDefaultAsync(n => n.Kind == r.Kind && n.Key == r.Key && !n.IsRemoved, ct)
            .ConfigureAwait(false);
        if (exact is not null || r.Key is null || !PathKeys.MatchesByCase(r.Key))
            return exact;
        return (await AnyCaseAsync(db.Nodes.Where(n => n.Kind == r.Kind && !n.IsRemoved), [r.Key], ct)
            .ConfigureAwait(false)).MinBy(n => n.Id);
    }

    /// <summary>
    ///     SQLite folds ASCII case only: other keys are matched by an any-case LIKE; both are narrowed here.
    /// </summary>
    private static async Task<List<GraphNode>> AnyCaseAsync(IQueryable<GraphNode> nodes, IReadOnlyList<string> keys,
        CancellationToken ct)
    {
        var ascii = keys.Where(k => !NeedsWildcards(k)).ToList();
        var rows = ascii.Count == 0
            ? []
            : await nodes.Where(n => ascii.Contains(EF.Functions.Collate(n.Key, "NOCASE"))).ToListAsync(ct)
                .ConfigureAwait(false);
        foreach (var key in keys.Where(NeedsWildcards))
        {
            var pattern = AnyCase(key);
            rows.AddRange(await nodes.Where(n => EF.Functions.Like(n.Key, pattern, "\\")).ToListAsync(ct)
                .ConfigureAwait(false));
        }

        return
        [
            .. rows.DistinctBy(n => n.Id)
                .Where(n => keys.Any(k => string.Equals(k, n.Key, StringComparison.OrdinalIgnoreCase)))
        ];
    }

    /// <summary>A letter SQLite cannot fold: outside ASCII and with another case.</summary>
    private static bool NeedsWildcards(string key)
    {
        return key.Any(ch => ch > 127 && char.ToUpperInvariant(ch) != char.ToLowerInvariant(ch));
    }

    /// <summary>An escaped LIKE pattern every casing of key matches; a superset, so narrow the rows.</summary>
    private static string AnyCase(string key)
    {
        var pattern = new StringBuilder(key.Length + 8);
        foreach (var ch in key)
            if (ch is '%' or '_' or '\\')
                pattern.Append('\\').Append(ch);
            else if (ch > 127 && char.ToUpperInvariant(ch) != char.ToLowerInvariant(ch))
                pattern.Append('_');
            else
                pattern.Append(ch);
        return pattern.ToString();
    }

    private static NodeView View(GraphNode n)
    {
        return new NodeView(n.Id, new NodeRef(n.Kind, n.Key), n.Label, n.OrgId, n.Fingerprint, n.IsUnresolved);
    }

    private Task<T> WriteAsync<T>(ChangeContext ctx,
        Func<GraphDbContext, DateTimeOffset, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        return _writer.WriteAsync(ctx, (s, c) => work(s.Db<GraphDbContext>(), s.Now, c), ct);
    }

    private Task<T> ReadAsync<T>(Func<GraphDbContext, CancellationToken, Task<T>> read, CancellationToken ct)
    {
        return _reader.ReadAsync(read, ct);
    }

    private sealed record AttrStamp(long Id, long Revision, string Origin, string SourcePath);
}