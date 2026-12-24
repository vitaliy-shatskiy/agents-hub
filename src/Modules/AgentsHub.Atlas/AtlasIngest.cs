using System.Globalization;
using AgentsHub.Graph;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.Sessions;
using AgentsHub.Storage;

namespace AgentsHub.Atlas;

/// <summary>
/// Writes an AtlasSnapshot, the whole Atlas: each slot replaces that parser's edges of that file, and every other
/// Atlas slot loses its edges, except under a kept tree. A slot of an origin, node kind or edge kind no Atlas parser
/// writes refuses the whole push before anything is written, so a push can never relabel a task, fact or card.
/// </summary>
public static class AtlasIngest
{
    // a session-summary slot writes only its own nodes and references from them: never a task's or fact's label or flag
    private static readonly IReadOnlySet<string> SessionNodeKinds = new HashSet<string>(StringComparer.Ordinal)
        { Graph.Domain.NodeKinds.SessionSummary, Graph.Domain.NodeKinds.File, Graph.Domain.NodeKinds.Commit };

    private static readonly IReadOnlySet<string> SessionTargetKinds = new HashSet<string>(StringComparer.Ordinal)
    {
        Graph.Domain.NodeKinds.Task, Graph.Domain.NodeKinds.Fact, Graph.Domain.NodeKinds.File,
        Graph.Domain.NodeKinds.Commit
    };

    /// <summary>Atlas origins that are no IGraphParser's: what the owner's push observes itself (D174).</summary>
    public static IReadOnlyList<string> NonParserOrigins { get; } = ["parser:deploy-probe"];

    /// <summary>Atlas origins only the hub writes (D183); a push never sends a slot of one.</summary>
    public static IReadOnlyList<string> HubOrigins { get; } = ["parser:overlay-commits"];

    // declared after NonParserOrigins: static initializers run in declaration order (CS8604)
    private static readonly Lazy<IReadOnlySet<string>> Known = new(() =>
        new AtlasSources(new AtlasOptions(new HarnessOptions(Path.GetTempPath()), new ProjectOptions(), 0, [])).Parsers
            .Select(Origin)
            .Concat(NonParserOrigins).ToHashSet(StringComparer.Ordinal));

    public static IReadOnlySet<string> Origins => Known.Value;

    /// <summary>Kept beside the parsers, which declare no kinds: a new kind missing here refuses its push.</summary>
    public static IReadOnlySet<string> NodeKinds { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "agent", "claude-md", "cli-verb", "decision", "file", "hook", "hook-verb", "mcp-server", "model", "package",
        "repo", "rpc", "rule",
        "script", "skill", "solution-project", "table", "test-project", "tool",
        "config", "command",
        "system", "container", "component", "scenario", "service", "account", "directory", "endpoint", "registry-key"
    };

    public static IReadOnlySet<string> EdgeKinds { get; } = new HashSet<string>(StringComparer.Ordinal)
        { "cites", "implements", "names", "references", "runs" };

    public static string Origin(IGraphParser parser)
    {
        ArgumentNullException.ThrowIfNull(parser);
        return "parser:" + parser.Name;
    }

    public static async Task<int> LiveEdgesAsync(IGraphService graph, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return (await graph.ParsedSourcesOfAsync([.. Origins], ct).ConfigureAwait(false)).Sum(s => s.Edges);
    }

    /// <param name="allowLargeDrop">Without it, a push that drops over half of the live Atlas edges or attribute
    ///     rows is refused.</param>
    /// <exception cref="RefusedException">An origin or kind no Atlas parser writes, or such a drop: nothing is
    ///     written.</exception>
    /// <param name="progress">Filled as slots are written.</param>
    /// <param name="sessionOrgs">Decides a session section's organisation; an undecided section is not written,
    ///     never personal by default.</param>
    public static async Task<AtlasIngestResult> IngestAsync(IGraphService graph, AtlasSnapshot snapshot,
        ChangeContext ctx, CancellationToken ct,
        bool allowLargeDrop = false, AtlasIngestProgress? progress = null, SessionOrgRule? sessionOrgs = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(snapshot);
        foreach (var slot in snapshot.Slots)
            Check(slot);
        // the push sends path keys, so no comparison reads the disk; a kept session file keeps all of its sections
        var kept = (snapshot.Kept ?? []).Select(t => t.Path.Replace('\\', '/').TrimEnd('/') + "/").ToList();
        var keptTexts = snapshot.Slots.Where(s =>
                s.Keep && string.Equals(s.Origin, SessionSummaryParser.Origin, StringComparison.Ordinal) &&
                !s.SourcePath.Contains('#', StringComparison.Ordinal))
            .Select(s => s.SourcePath + "#").ToList();

        bool Kept(string path)
        {
            return kept.Any(k => path.StartsWith(k, PathKeys.Comparison)) ||
                   keptTexts.Any(k => path.StartsWith(k, PathKeys.Comparison));
        }

        var errors = new List<string>();
        var refusedSessions = new HashSet<string>(StringComparer.Ordinal);
        snapshot = snapshot with
        {
            Slots = [.. snapshot.Slots.Select(s => Classified(s, sessionOrgs, errors, refusedSessions))]
        };
        var live = await graph.ParsedSourcesOfAsync([.. Origins], ct).ConfigureAwait(false);
        if (!allowLargeDrop)
            RefuseLargeDrop(snapshot, live, Kept);
        var pushed = new HashSet<string>(PathKeys.Comparer);
        progress ??= new AtlasIngestProgress();
        var (written, added, removed) = await WriteSlotsAsync(graph, snapshot, refusedSessions, pushed, errors,
            progress, ctx, ct).ConfigureAwait(false);
        var (gone, dropped) = await DropGoneAsync(graph, snapshot, live, pushed, Kept, progress, ctx, ct)
            .ConfigureAwait(false);
        return new AtlasIngestResult(written, added, removed + gone, dropped, errors, progress.PerOrg);
    }

    // edges and attribute rows are judged separately: many rows that stay never hide the edges that go
    private static void RefuseLargeDrop(AtlasSnapshot snapshot, IReadOnlyList<ParsedSlot> live, Func<string, bool> kept)
    {
        var incoming = new Dictionary<string, (int Edges, int Attrs)>(PathKeys.Comparer);
        foreach (var slot in snapshot.Slots)
            incoming[slot.Origin + "|" + slot.SourcePath] = slot.Keep
                ? (int.MaxValue, int.MaxValue)
                : (slot.Edges.DistinctBy(e => (e.From, e.Kind, e.To)).Count(),
                    (slot.Attrs ?? []).DistinctBy(a => a.Node).Count());
        long edgesLive = live.Sum(s => (long)s.Edges),
            attrsLive = live.Sum(s => (long)s.Attrs),
            edgesLost = 0,
            attrsLost = 0;
        foreach (var s in live.Where(s => !kept(s.SourcePath)))
        {
            var (edges, attrs) = incoming.GetValueOrDefault(s.Origin + "|" + s.SourcePath);
            edgesLost += Math.Max(0, s.Edges - edges);
            attrsLost += Math.Max(0, s.Attrs - attrs);
        }

        if (edgesLost * 2 > edgesLive || attrsLost * 2 > attrsLive)
            throw new RefusedException(string.Create(CultureInfo.InvariantCulture,
                $"this push would drop {edgesLost} of the hub's {edgesLive} Atlas edges and {attrsLost} of its {attrsLive} attribute rows, more than half of one of them: check the landscape configuration (a tree or repository left out, a drive away), or push with --allow-large-drop; nothing was written"));
    }

    private static async Task<(int Written, int Added, int Removed)> WriteSlotsAsync(IGraphService graph,
        AtlasSnapshot snapshot, HashSet<string> refusedSessions, HashSet<string> pushed, List<string> errors,
        AtlasIngestProgress progress, ChangeContext ctx, CancellationToken ct)
    {
        int written = 0, added = 0, removed = 0;
        foreach (var slot in snapshot.Slots)
        {
            pushed.Add(slot.Origin + "|" + slot.SourcePath);
            if (refusedSessions.Contains(slot.SourcePath) &&
                string.Equals(slot.Origin, SessionSummaryParser.Origin, StringComparison.Ordinal))
            {
                progress.Count(slot.OrgId, AtlasOrgCounts.Zero, slot.SourcePath);
                progress.Refused++;
                continue;
            }

            if (slot.Keep)
                continue;
            try
            {
                // always a list: the slot's attribute rows become exactly the push's
                var diff = await graph.ReplaceEdgesAsync(slot.OrgId, slot.Origin, slot.SourcePath, slot.Edges,
                    slot.Nodes, slot.Attrs ?? [], ctx, ct).ConfigureAwait(false);
                (written, added, removed) = (written + 1, added + diff.Added, removed + diff.Removed);
                progress.Count(slot.OrgId, new AtlasOrgCounts(1, diff.Added, diff.Removed, 0, diff.AttrsChanged),
                    slot.SourcePath);
                progress.Wrote = true;
            }
            catch (Exception ex) when (ex is RefusedException or NotFoundException)
            {
                errors.Add($"{slot.SourcePath}: {slot.Origin}: {ex.Message}");
                // a refused slot counts its organisation, so that scope sees the run as its own
                progress.Count(slot.OrgId, AtlasOrgCounts.Zero, slot.SourcePath);
                progress.Refused++;
            }
        }

        return (written, added, removed);
    }

    private static async Task<(int Removed, int Dropped)> DropGoneAsync(IGraphService graph, AtlasSnapshot snapshot,
        IReadOnlyList<ParsedSlot> live, HashSet<string> pushed, Func<string, bool> kept, AtlasIngestProgress progress,
        ChangeContext ctx, CancellationToken ct)
    {
        int removed = 0, dropped = 0;
        foreach (var source in live.Where(s => pushed.Add(s.Origin + "|" + s.SourcePath) && !kept(s.SourcePath)))
        {
            ct.ThrowIfCancellationRequested();
            var gone = (await graph
                .ReplaceEdgesAsync(snapshot.HarnessOrgId, source.Origin, source.SourcePath, [], null, [], ctx, ct)
                .ConfigureAwait(false)).Removed;
            removed += gone;
            dropped++;
            progress.Wrote = true;
            // the drop belongs to the slot's own organisation, never the harness's by default
            progress.Count(source.OrgId != 0 ? source.OrgId : snapshot.HarnessOrgId, new AtlasOrgCounts(0, 0, gone, 1, 0),
                source.SourcePath);
        }

        return (removed, dropped);
    }

    private static void Check(AtlasSlot slot)
    {
        if (!Origins.Contains(slot.Origin))
            throw new RefusedException(
                $"origin {slot.Origin} ({slot.SourcePath}) is not an Atlas parser's: a push writes only {string.Join(", ", Origins.Order(StringComparer.Ordinal))}");
        if (string.Equals(slot.Origin, SessionSummaryParser.Origin, StringComparison.Ordinal))
        {
            CheckSession(slot);
            return;
        }

        RefuseFirst(slot.Nodes.Select(n => n.Ref).Concat(slot.Edges.SelectMany(e => new[] { e.From, e.To }))
                .Concat((slot.Attrs ?? []).Select(a => a.Node)).Where(n => !NodeKinds.Contains(n.Kind)),
            node => $"{slot.SourcePath}: {slot.Origin}: node {node} is of a kind no Atlas parser writes; nothing was written");
        RefuseFirst(slot.Edges.Where(e => !EdgeKinds.Contains(e.Kind)),
            edge => $"{slot.SourcePath}: {slot.Origin}: edge kind {edge.Kind} is not an Atlas parser's; nothing was written");
    }

    // a section the rule cannot decide is reported and left as the hub holds it
    private static AtlasSlot Classified(AtlasSlot slot, SessionOrgRule? rule, List<string> errors,
        HashSet<string> refused)
    {
        if (slot.Keep || !string.Equals(slot.Origin, SessionSummaryParser.Origin, StringComparison.Ordinal))
            return slot;
        try
        {
            if (rule is null)
                throw new RefusedException(
                    "this hub has no work-term rule for session summaries; the section is not written");
            return slot with { OrgId = rule(slot.OrgId, AtlasSessions.Words(slot)) };
        }
        catch (RefusedException ex)
        {
            errors.Add($"{slot.SourcePath}: {slot.Origin}: {ex.Message}");
            refused.Add(slot.SourcePath);
            return slot;
        }
    }

    private static void CheckSession(AtlasSlot slot)
    {
        // the key is the slot's source path: one section per slot
        if (!slot.Keep && !slot.SourcePath.Contains('#', StringComparison.Ordinal))
            throw new RefusedException(
                $"{slot.SourcePath}: {slot.Origin}: a session summary's slot is one section (<path>#<n>); nothing was written");
        RefuseFirst(slot.Nodes.Select(n => n.Ref).Concat((slot.Attrs ?? []).Select(a => a.Node))
                .Concat(slot.Edges.Select(e => e.From))
                .Where(n => string.Equals(n.Kind, Graph.Domain.NodeKinds.SessionSummary, StringComparison.Ordinal) &&
                            !string.Equals(n.Key, slot.SourcePath, StringComparison.Ordinal)),
            node => $"{slot.SourcePath}: {slot.Origin}: node {node} is not this slot's section; nothing was written");
        RefuseFirst(slot.Nodes.Select(n => n.Ref).Where(n => !SessionNodeKinds.Contains(n.Kind)),
            node => $"{slot.SourcePath}: {slot.Origin}: node {node} is of a kind a session summary does not label; nothing was written");
        RefuseFirst((slot.Attrs ?? []).Select(a => a.Node)
                .Where(n => !string.Equals(n.Kind, Graph.Domain.NodeKinds.SessionSummary, StringComparison.Ordinal)),
            node => $"{slot.SourcePath}: {slot.Origin}: node {node} is no session summary and gets no attributes from one; nothing was written");
        RefuseFirst(slot.Edges.Where(e => !IsSessionReference(e)),
            edge => $"{slot.SourcePath}: {slot.Origin}: edge {edge.From} -{edge.Kind}-> {edge.To} is no session summary's reference; nothing was written");
    }

    private static bool IsSessionReference(EdgeDraft edge)
    {
        return string.Equals(edge.From.Kind, Graph.Domain.NodeKinds.SessionSummary, StringComparison.Ordinal) &&
               string.Equals(edge.Kind, Graph.Domain.EdgeKinds.References, StringComparison.Ordinal) &&
               SessionTargetKinds.Contains(edge.To.Kind);
    }

    private static void RefuseFirst<T>(IEnumerable<T> offending, Func<T, string> message)
    {
        using var e = offending.GetEnumerator();
        if (e.MoveNext())
            throw new RefusedException(message(e.Current));
    }
}