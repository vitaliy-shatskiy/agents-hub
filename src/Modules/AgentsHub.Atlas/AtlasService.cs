using System.Globalization;
using System.Text;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Formats;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Atlas;

/// <summary>
/// The agents' map queries (D86): read-only views over the Graph module, answered as TOON text (D17) with what was
/// left out counted (D16). Scope: a question sees the personal organisations plus, asked from a project, that
/// project's organisation, so work data never shows to a question from elsewhere; with an AtlasScope the caller's
/// memory scope applies (architecture 8.1). What the scope does not see does not exist: no row, count, walk step or candidate.
/// The number of store reads depends on the question, never on the graph's size.
/// Subjects resolve as kind:key, then a unique key suffix (a non-file wins over its file), then a unique label.
/// </summary>
public sealed partial class AtlasService(
    IGraphService graph,
    IUbtService ubt,
    AtlasGenerations? generations = null,
    AtlasViewOptions? viewOptions = null)
    : IAtlasService
{
    /// <summary>The most rows an answer shows, and the most nodes a walk keeps.</summary>
    public const int MaxLimit = 200;

    public const int Candidates = 5;

    private const int RunsHops = 3;
    private const int Lookup = 51;

    private static readonly string[] DependsOnKinds = [EdgeKinds.References, EdgeKinds.Runs, EdgeKinds.Names];

    private static readonly string[] DependedOnByKinds =
        [EdgeKinds.References, EdgeKinds.Runs, EdgeKinds.Names, EdgeKinds.Cites, EdgeKinds.LinksTo];

    private static readonly string[] EdgeFields = ["edge", "kind", "key", "label", "unresolved"];
    private static readonly string[] RunsFields = ["hops", "kind", "key", "label", "via", "unresolved"];
    private static readonly string[] DecisionFields = ["decision", "files", "file"];

    private readonly IGraphService _graph = graph ?? throw new ArgumentNullException(nameof(graph));
    private readonly IUbtService _ubt = ubt ?? throw new ArgumentNullException(nameof(ubt));

    public Task<(IReadOnlyList<AtlasGenerationView> Items, bool HasMore)> GenerationsAsync(
        IReadOnlyCollection<long> orgs, long? beforeId, int limit,
        CancellationToken ct, IReadOnlyCollection<string>? hidden = null)
    {
        return generations is null
            ? throw new NotSupportedException("this Atlas service was built without its generations (AtlasGenerations)")
            : generations.PageAsync(orgs, beforeId, limit, ct, hidden);
    }

    public async Task<AtlasAnswer> AskAsync(AtlasQuery query, CancellationToken ct, AtlasScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {query.Limit} is outside 1..{MaxLimit}");
        if (string.IsNullOrWhiteSpace(query.Subject))
            throw new RefusedException("an atlas question needs a subject: kind:key, the end of a key, or a label");
        var orgs = scope is null
            ? new Read(_graph, await ScopeAsync(query.Project, ct).ConfigureAwait(false), null)
            : new Read(Seen(scope), Orgs(scope), scope.Admit);
        var subject = await ResolveAsync(query.Subject.Trim(), orgs, ct).ConfigureAwait(false);
        var head = new StringBuilder().Append(Toon.Line("subject", subject.Ref.ToString())).Append('\n');
        var (name, fields, page) = query.Question switch
        {
            AtlasQuestion.DependsOn => ("dependsOn", EdgeFields,
                await EdgesAsync(subject, DependsOnKinds, true, orgs, query.Limit, ct).ConfigureAwait(false)),
            AtlasQuestion.DependedOnBy => ("dependedOnBy", EdgeFields,
                await EdgesAsync(subject, DependedOnByKinds, false, orgs, query.Limit, ct).ConfigureAwait(false)),
            AtlasQuestion.Runs => ("runs", RunsFields,
                await RunsAsync(subject, orgs, query.Limit, ct).ConfigureAwait(false)),
            AtlasQuestion.Decisions => ("decisions", DecisionFields,
                await DecisionsAsync(subject, head, orgs, query.Limit, ct).ConfigureAwait(false)),
            _ => throw new RefusedException($"atlas question {query.Question} is not known")
        };
        head.Append(Toon.Table(name, fields, page.Rows));
        if (page.Hidden > 0)
            head.Append(Toon.Line("more",
                string.Create(CultureInfo.InvariantCulture,
                    $"{page.Hidden}{(page.OrMore ? " or more" : "")} not shown"))).Append('\n');
        return new AtlasAnswer(head.ToString(), page.Rows.Count, page.Hidden > 0);
    }

    private async Task<IReadOnlyCollection<long>> ScopeAsync(string? project, CancellationToken ct)
    {
        var orgs = await _ubt.OrgsAsync(ct).ConfigureAwait(false);
        var visible = orgs.Where(o => o.DataClass == DataClass.Personal).Select(o => o.Id).ToHashSet();
        if (string.IsNullOrWhiteSpace(project))
            return visible;
        var key = project.Trim();
        var found = (await _ubt.ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p =>
                        string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
                    ?? throw new NotFoundException($"project {key} does not exist");
        visible.Add(found.OrgId);
        return visible;
    }

    private async Task<NodeView> ResolveAsync(string subject, Read read, CancellationToken ct)
    {
        string? kind = null;
        var typed = subject;
        var colon = subject.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0 && NodeKinds.All.Contains(subject[..colon]))
        {
            kind = subject[..colon];
            typed = subject[(colon + 1)..];
            if (typed.Length == 0)
                throw new RefusedException($"'{subject}' names a kind and no key");
        }

        var text = PathKeys.Canonical(typed) ?? typed;
        if (kind is not null && await ExactAsync(kind, [text, typed], read, ct).ConfigureAwait(false) is { } exact)
            return exact;
        var found = await read.Graph.FindNodesAsync(text, Lookup, read.OrgIds, ct, kind, read.Admit)
            .ConfigureAwait(false);
        var byKey = found.Where(m => m.ByKey).Select(m => m.Node).ToList();
        var byLabel = found.Where(m => !m.ByKey).Select(m => m.Node).ToList();
        if ((OneOf(byKey) ?? (byKey.Count == 0 ? OneOf(byLabel) : null)) is { } one)
            return one;
        var all = byKey.Concat(byLabel).ToList();
        if (all.Count == 0)
            throw new NotFoundException($"no node matches '{subject}': give kind:key, the end of a key or a label");
        var count = found.Count >= Lookup ? $"{all.Count} or more" : all.Count.ToString(CultureInfo.InvariantCulture);
        var listed = string.Join(", ", all.Take(Candidates).Select(n => n.Ref.ToString()));
        throw new NotFoundException(
            $"'{subject}' matches {count} nodes: {listed}{(all.Count > Candidates ? ", ..." : "")}; give kind:key");
    }

    private async Task<NodeView?> ExactAsync(string kind, string[] keys, Read read, CancellationToken ct)
    {
        foreach (var key in keys.Distinct(StringComparer.Ordinal))
            if (await _graph.NodeAsync(new NodeRef(kind, key), ct).ConfigureAwait(false) is { } exact
                && read.OrgIds.Contains(exact.OrgId)
                && (read.Admit is null || (await read.Admit([exact], ct).ConfigureAwait(false)).Contains(exact.Id)))
                return exact;
        return null;
    }

    private static NodeView? OneOf(List<NodeView> nodes)
    {
        if (nodes.Count == 1)
            return nodes[0];
        if (nodes.Count < 2 || nodes.Select(n => n.Ref.Key).Distinct(StringComparer.Ordinal).Count() != 1)
            return null;
        var things = nodes.Where(n => !string.Equals(n.Ref.Kind, NodeKinds.File, StringComparison.Ordinal)).ToList();
        return things.Count == 1 ? things[0] : null;
    }

    // one row per edge kind and node; one bounded read per kind
    private static async Task<Page> EdgesAsync(NodeView subject, string[] kinds, bool outgoing, Read read, int limit,
        CancellationToken ct)
    {
        var rows = new List<IReadOnlyList<object?>>();
        var hidden = 0;
        foreach (var kind in kinds)
        {
            var page = await read.Graph.AdjacentAsync(subject.Id, kind, outgoing, read.OrgIds, limit, ct, read.Admit)
                .ConfigureAwait(false);
            var shown = page.Nodes.Take(limit - rows.Count).ToList();
            rows.AddRange(shown.Select(n => (IReadOnlyList<object?>)
                [kind, n.Ref.Kind, n.Ref.Key, n.Label, n.IsUnresolved]));
            hidden += page.Total - shown.Count;
        }

        return new Page(rows, hidden);
    }

    // breadth first over runs edges; each node once, by the smallest edge id of its level; a cut level ends the walk
    private static async Task<Page> RunsAsync(NodeView subject, Read read, int limit, CancellationToken ct)
    {
        var byId = new Dictionary<long, NodeView> { [subject.Id] = subject };
        var walked = new List<(int Hops, NodeView Node, NodeView Via)>();
        var frontier = new List<long> { subject.Id };
        var (hidden, orMore) = (0, false);
        for (var hops = 1; hops <= RunsHops && frontier.Count > 0; hops++)
        {
            var room = MaxLimit - walked.Count;
            var step = await read.Graph
                .StepAsync(frontier, EdgeKinds.Runs, [.. byId.Keys], read.OrgIds, Math.Max(room, 1), ct, read.Admit)
                .ConfigureAwait(false);
            var kept = step.Nodes.Take(room).ToList();
            foreach (var reached in kept)
            {
                walked.Add((hops, reached.Node, byId[reached.ViaId]));
                byId[reached.Node.Id] = reached.Node;
            }

            if (step.Total > kept.Count)
            {
                hidden += step.Total - kept.Count;
                orMore = hops < RunsHops; // what the left-out nodes run was never looked at
                break;
            }

            frontier = [.. kept.Select(r => r.Node.Id)];
        }

        var shown = walked.Take(limit).ToList();
        return new Page(
            [
                .. shown.Select(r => (IReadOnlyList<object?>)
                    [r.Hops, r.Node.Ref.Kind, r.Node.Ref.Key, r.Node.Label, r.Via.Ref.ToString(), r.Node.IsUnresolved])
            ],
            hidden + walked.Count - shown.Count, orMore);
    }

    private static async Task<Page> DecisionsAsync(NodeView subject, StringBuilder head, Read read, int limit,
        CancellationToken ct)
    {
        var page = FilesOf(subject) is { } files
            ? await read.Graph.CitationsAsync(files, NodeKinds.Decision, read.OrgIds, limit, ct, read.Admit)
                .ConfigureAwait(false)
            : new CitationPage(0, [], 0);
        head.Append(Toon.Line("files", page.Files)).Append('\n');
        var sharedLabels = page.Cited.GroupBy(c => c.Node.Label, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        return new Page(
            [
                .. page.Cited.Select(c => (IReadOnlyList<object?>)
                    [sharedLabels.Contains(c.Node.Label) ? c.Node.Ref.Key : c.Node.Label, c.Files, c.FirstFile])
            ],
            page.Total - page.Cited.Count);
    }

    // null for a project whose key names no folder
    private static FileSet? FilesOf(NodeView subject)
    {
        switch (subject.Ref.Kind)
        {
            case NodeKinds.File:
                return FileSet.Of(subject.Id);
            case NodeKinds.SolutionProject or NodeKinds.TestProject:
                var slash = subject.Ref.Key.LastIndexOf('/', StringComparison.Ordinal);
                return slash <= 0 ? null : FileSet.Under(subject.Ref.Key[..slash]);
            case NodeKinds.Repo:
                return FileSet.Under(subject.Ref.Key);
            default:
                return FileSet.Implementing(subject.Id);
        }
    }

    private sealed record Read(IGraphService Graph, IReadOnlyCollection<long> OrgIds, AdmitNodes? Admit);

    /// <summary>The rows shown, how many were left out, and whether that count is a lower bound.</summary>
    private sealed record Page(List<IReadOnlyList<object?>> Rows, int Hidden, bool OrMore = false);
}