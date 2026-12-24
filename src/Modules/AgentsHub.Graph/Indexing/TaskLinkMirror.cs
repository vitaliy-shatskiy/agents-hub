using AgentsHub.Graph.Domain;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentsHub.Graph.Indexing;

public sealed record MirrorRun(
    int Projects,
    int Added,
    int Removed,
    int CrossOrg,
    int SlotsEmptied,
    IReadOnlyList<TaskNodePlacement> Placed);

/// <summary>A task node that sat in From while its task lives in To.</summary>
public sealed record TaskNodePlacement(string Key, long From, long To);

/// <summary>
/// UBT task links mirrored into the graph (D153), one slot per project; UBT stays the source of truth (D84).
/// placeBatch caps one placing write, so transactions stay short.
/// </summary>
public sealed partial class TaskLinkMirror(
    IGraphService graph,
    IUbtService ubt,
    ILogger<TaskLinkMirror>? log = null,
    int placeBatch = 500)
{
    public const string Origin = "parser:task-links";

    private readonly ILogger _log = log ?? NullLogger<TaskLinkMirror>.Instance;

    private readonly int _placeBatch = placeBatch >= 1
        ? placeBatch
        : throw new ArgumentOutOfRangeException(nameof(placeBatch), placeBatch, "at least 1");

    /// <summary>The slot's source: not a file, so no index run drops it as vanished.</summary>
    public static string SourceOf(string projectKey)
    {
        return "ubt:" + projectKey;
    }

    /// <summary>
    /// Places stray task nodes, then per project places each end in its own organisation and replaces its slot, so a
    /// cross-organisation link is a work-class edge between nodes that keep their own. A second run writes nothing.
    /// </summary>
    public async Task<MirrorRun> ReconcileAsync(ChangeContext ctx, CancellationToken ct)
    {
        // a work source may have created a task node in its own organisation; placed, not raised: UBT is the
        // source of truth
        var placed = await StrayTaskNodesAsync(ct).ConfigureAwait(false);
        var moved = 0;
        foreach (var byOrg in placed.GroupBy(s => s.To).OrderBy(g => g.Key))
            foreach (var batch in byOrg.Chunk(_placeBatch))
            {
                moved += await graph.PlaceNodesAsync(byOrg.Key, [.. batch.Select(s => Node(s.Key))], Origin, ctx, ct)
                    .ConfigureAwait(false);
                // a Warning per committed batch: a later failure must not lose the trace, and a service log keeps
                // no Information
                foreach (var p in batch)
                    LogPlaced(_log, p.Key, p.From, p.To);
            }

        if (moved != placed.Count)
            LogPlacedOtherThanPlanned(_log, placed.Count, moved);
        var projects = await ubt.ProjectsAsync(ct).ConfigureAwait(false);
        var slots = (await graph.ParsedSourcesOfAsync([Origin], ct).ConfigureAwait(false))
            .Where(s => s.Origin == Origin).Select(s => s.SourcePath).ToHashSet(StringComparer.Ordinal);
        int added = 0, removed = 0, crossOrg = 0, emptied = 0;
        foreach (var p in projects.OrderBy(p => p.Id))
        {
            var source = SourceOf(p.Key);
            var links = await ubt.ProjectLinksAsync(p.Key, ct).ConfigureAwait(false);
            if (links.Count == 0 && !slots.Contains(source))
                continue;
            // place ends before the edges: ReplaceEdgesAsync would create a missing end in the project's organisation
            var ends = links.SelectMany(l => new[] { (Key: l.From, Org: l.FromOrgId), (Key: l.To, Org: l.ToOrgId) })
                .Distinct();
            foreach (var byOrg in ends.GroupBy(e => e.Org).OrderBy(g => g.Key))
                await graph.PlaceNodesAsync(byOrg.Key,
                        [.. byOrg.Select(e => e.Key).Distinct().Order(StringComparer.Ordinal).Select(Node)], Origin,
                        ctx, ct)
                    .ConfigureAwait(false);
            var diff = await graph.ReplaceEdgesAsync(p.OrgId, Origin, source, [.. links.Select(Edge)], ctx, ct)
                .ConfigureAwait(false);
            added += diff.Added;
            removed += diff.Removed;
            crossOrg += links.Count(l => l.FromOrgId != l.ToOrgId);
        }

        var listed = projects.Select(p => SourceOf(p.Key)).ToHashSet(StringComparer.Ordinal);
        var vanished = slots.Where(s => !listed.Contains(s)).Order(StringComparer.Ordinal).ToList();
        if (vanished.Count > 0)
        {
            // an empty slot creates no node: any organisation will do
            var org = (await ubt.OrgsAsync(ct).ConfigureAwait(false)).Min(o => o.Id);
            foreach (var source in vanished)
            {
                removed += (await graph.ReplaceEdgesAsync(org, Origin, source, [], ctx, ct).ConfigureAwait(false))
                    .Removed;
                emptied++;
            }
        }

        return new MirrorRun(projects.Count, added, removed, crossOrg, emptied, placed);
    }

    /// <summary>Task nodes outside their task's organisation, read without writing.</summary>
    public async Task<IReadOnlyList<TaskNodePlacement>> StrayTaskNodesAsync(CancellationToken ct)
    {
        var nodes = await graph.NodesOfKindAsync(NodeKinds.Task, ct).ConfigureAwait(false);
        if (nodes.Count == 0)
            return [];
        var orgs = await ubt.TaskOrgsAsync([.. nodes.Select(n => n.Ref.Key)], ct).ConfigureAwait(false);
        return
        [
            .. nodes.Where(n => orgs.TryGetValue(n.Ref.Key, out var org) && org != n.OrgId)
                .Select(n => new TaskNodePlacement(n.Ref.Key, n.OrgId, orgs[n.Ref.Key]))
        ];
    }

    private static NodeRef Node(string displayId)
    {
        return new NodeRef(NodeKinds.Task, displayId);
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "task node {Key} moved from organisation {From} to {To}, the organisation of its UBT task")]
    static partial void LogPlaced(ILogger log, string key, long from, long to);

    // another writer moved a listed node between read and write
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "the task-link mirror planned {Planned} task node moves, the graph made {Moved}")]
    static partial void LogPlacedOtherThanPlanned(ILogger log, int planned, int moved);

    private static EdgeDraft Edge(ProjectLink l)
    {
        return l.Type switch
        {
            LinkTypes.Blocks or LinkTypes.ConditionalBlocks =>
                new EdgeDraft(Node(l.From), EdgeKinds.Blocks, Node(l.To)),
            LinkTypes.WaitsFor => new EdgeDraft(Node(l.To), EdgeKinds.Blocks, Node(l.From)),
            LinkTypes.ParentChild => new EdgeDraft(Node(l.From), EdgeKinds.Holds, Node(l.To)),
            _ => new EdgeDraft(Node(l.From), EdgeKinds.Relates, Node(l.To))
        };
    }
}