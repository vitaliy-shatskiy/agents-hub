using System.Globalization;
using System.Text.Json;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Storage;

namespace AgentsHub.Atlas.Overlay;

/// <summary>What one run of the commit overlay did; Notes say what git could not read or what was left out.</summary>
public sealed record CommitOverlayRun(bool Wrote, IReadOnlyList<long> Orgs, IReadOnlyList<string> Notes, int Files);

/// <summary>
/// The commit overlay (D175, D183): per repository, the commit dates of the last WindowDays days on file and project
/// nodes - dates, never counts or "days ago", so an unchanged window writes nothing. The hub is its only writer.
/// A repository git cannot read keeps its rows and is noted; a slot of a repository no longer configured is emptied.
/// </summary>
/// <param name="history">The hub's git reader; null = git is not configured.</param>
/// <param name="repositories">The configured repositories, each with its organisation.</param>
/// <param name="time">The clock.</param>
/// <param name="setupNotes">What the hub could not set up, said with every run's notes.</param>
/// <param name="leftOut">Repositories left out of the list; while any is, no stored slot is retired.</param>
public sealed class CommitCounts(
    ICommitHistory? history,
    IReadOnlyList<IndexRoot> repositories,
    TimeProvider? time = null,
    IReadOnlyList<string>? setupNotes = null,
    int leftOut = 0)
{
    public const string Origin = "parser:overlay-commits";

    public const int WindowDays = 30;

    /// <summary>The origins whose project nodes (keyed by .csproj path) get the merged rows.</summary>
    private static readonly string[] ProjectOrigins = ["parser:csproj", "parser:slnx"];

    private readonly IReadOnlyList<IndexRoot> _repositories =
        repositories ?? throw new ArgumentNullException(nameof(repositories));

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public static string SourcePath(string repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return "git:" + Key(repository);
    }

    private static string Key(string repository)
    {
        return (TextRefScan.NormalizePath(repository) ?? repository.Replace('\\', '/')).TrimEnd('/');
    }

    /// <summary>The start of the window: the UTC midnight WindowDays days back.</summary>
    public DateTimeOffset Since()
    {
        return new DateTimeOffset(_time.GetUtcNow().UtcDateTime.Date.AddDays(-WindowDays), TimeSpan.Zero);
    }

    /// <summary>The overlay's slots now and the run's notes; a null projectsOf merges no project nodes.</summary>
    public async Task<(IReadOnlyList<AtlasSlot> Slots, IReadOnlyList<string> Notes)> ReadAsync(
        Func<long, CancellationToken, Task<IReadOnlyList<NodeRef>>>? projectsOf,
        CancellationToken ct)
    {
        var notes = new List<string>(setupNotes ?? []);
        var slots = new List<AtlasSlot>();
        var repos = _repositories.GroupBy(r => Key(r.Path), PathKeys.Comparer)
            .Select(g => (g.Key, g.First().Path, g.First().OrgId))
            .OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
        if (repos.Count == 0)
            return (slots, notes);
        if (history is null)
        {
            notes.Add("commit overlay: git is not configured on this hub: no commit dates are computed");
            return (slots, notes);
        }

        var since = Since();
        var known = repos.Select(r => r.Path).ToList();
        foreach (var repo in repos)
        {
            ct.ThrowIfCancellationRequested();
            var commits = await history.CommitDaysAsync(repo.Path, since, known, ct).ConfigureAwait(false);
            if (commits.Problem is { } problem)
            {
                notes.Add($"commit overlay: {repo.Key}: {problem}; its commit dates stay as they were");
                continue;
            }

            if (commits.Cut)
                notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"commit overlay: {repo.Key}: git listed over {CommitHistoryLimits.MaxLines} lines; the older commits of the window are not counted"));
            if (commits.TreeCut)
                notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"commit overlay: {repo.Key}: the tree of HEAD lists over {CommitHistoryLimits.MaxLines} lines; the committed files were not checked against it (a deleted or renamed file of the window may be among them)"));
            if (commits.Unreadable > 0)
                notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"commit overlay: {repo.Key}: {commits.Unreadable} listed paths were not taken (a name git quotes)"));
            // git's own answer is checked again: only days inside the window, each file once
            var files = commits.Files.Where(f => f.Days.Count > 0 && f.LastCommitAt >= since)
                // a day carries the commit's own offset, so the window's first instant can read as the day before
                .Select(f => (Key: repo.Key + "/" + f.Path, f.LastCommitAt,
                    Days: f.Days.Where(d => d >= DateOnly.FromDateTime(since.UtcDateTime).AddDays(-1)).ToList()))
                .Where(f => f.Days.Count > 0).ToList();
            var attrs = files
                .Select(f => new NodeAttrDraft(new NodeRef(NodeKinds.File, f.Key), Row(f.Days, f.LastCommitAt)))
                .ToList();
            if (projectsOf is not null)
                foreach (var project in (await projectsOf(repo.OrgId, ct).ConfigureAwait(false)).DistinctBy(p => p)
                         .OrderBy(p => p.Kind, StringComparer.Ordinal)
                         .ThenBy(p => p.Key, StringComparer.Ordinal))
                {
                    var cut = project.Key.LastIndexOf('/', StringComparison.Ordinal);
                    if (cut <= 0 || !project.Key.StartsWith(repo.Key + "/", PathKeys.Comparison))
                        continue;
                    var folder = project.Key[..(cut + 1)];
                    var under = files.Where(f => f.Key.StartsWith(folder, PathKeys.Comparison)).ToList();
                    if (under.Count > 0)
                        attrs.Add(new NodeAttrDraft(project,
                            Row([.. under.SelectMany(f => f.Days).Distinct().Order()],
                                under.Max(f => f.LastCommitAt))));
                }

            slots.Add(new AtlasSlot(repo.OrgId, Origin, "git:" + repo.Key, [], [], Attrs: attrs));
        }

        return (slots, notes);
    }

    private static string Row(IReadOnlyList<DateOnly> days, DateTimeOffset last)
    {
        return AttrJson.Canonical(JsonSerializer.Serialize(new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            ["commitDays"] = days.Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList(),
            ["lastCommitAt"] =
                last.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)
        }));
    }

    /// <summary>
    ///     Merges rows into one, each commit day once (one commit may touch both files); null, never zero, when none
    ///     holds a date.
    /// </summary>
    public static string? Merged(IEnumerable<string> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var days = new SortedSet<DateOnly>();
        DateTimeOffset? last = null;
        foreach (var json in rows)
        {
            using var doc = JsonDocument.Parse(json);
            var row = doc.RootElement;
            if (row.ValueKind != JsonValueKind.Object)
                continue;
            if (row.TryGetProperty("commitDays", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var d in list.EnumerateArray())
                    if (d.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(d.GetString(), "yyyy-MM-dd",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                        days.Add(day);
            if (row.TryGetProperty("lastCommitAt", out var at) && at.ValueKind == JsonValueKind.String
                                                               && DateTimeOffset.TryParse(at.GetString(),
                                                                   CultureInfo.InvariantCulture,
                                                                   DateTimeStyles.AssumeUniversal, out var when) &&
                                                               (last is null || when > last))
                last = when;
        }

        if (days.Count == 0 || last is not { } latest)
            return null;
        return Row([.. days], latest);
    }

    public async Task<CommitOverlayRun> WriteAsync(IGraphService graph, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var capped = new SortedSet<long>();
        var (slots, notes) = await ReadAsync(async (org, token) =>
        {
            var projects = await graph.ParsedSetAsync(ProjectOrigins,
                    [NodeKinds.SolutionProject, NodeKinds.TestProject], [org], AtlasViews.NodeCap, 1, token)
                .ConfigureAwait(false);
            if (projects.NodesCapped)
                capped.Add(org);
            return [.. projects.Nodes.Select(n => n.Node.Ref)];
        }, ct).ConfigureAwait(false);
        var wrote = false;
        var orgs = slots.Select(s => s.OrgId).ToHashSet();
        var said = new List<string>(notes);
        // never silent: projects past the cap get no merged dates this run
        said.AddRange(capped.Select(org => string.Create(CultureInfo.InvariantCulture,
            $"commit overlay: organisation {org} holds over {AtlasViews.NodeCap} project nodes; the projects past that get no merged commit dates")));
        foreach (var slot in slots)
        {
            ct.ThrowIfCancellationRequested();
            var diff = await graph
                .ReplaceEdgesAsync(slot.OrgId, slot.Origin, slot.SourcePath, [], [], slot.Attrs ?? [], ctx, ct)
                .ConfigureAwait(false);
            wrote |= diff.NodeAttrsChanged + diff.Reclassed > 0;
        }

        // a push never drops a hub origin, so the hub retires the slot of a repository no longer configured; an
        // unreadable one is still configured
        var configured = _repositories.Select(r => "git:" + Key(r.Path)).ToHashSet(PathKeys.Comparer);
        var left = (await graph.ParsedSourcesOfAsync([Origin], ct).ConfigureAwait(false))
            .Where(s => !configured.Contains(s.SourcePath))
            .OrderBy(s => s.SourcePath, StringComparer.Ordinal).ToList();
        // an empty or half-read configuration erases nothing
        var kept = _repositories.Count == 0 ? "no repository is configured" :
            leftOut > 0 ? "a configured repository was left out" : null;
        if (kept is not null && left.Count > 0)
            said.Add(
                $"commit overlay: {kept}: nothing is retired; the stored commit dates of {string.Join(", ", left.Select(s => s.SourcePath["git:".Length..]))} stay as they were");
        foreach (var gone in kept is null ? left : [])
        {
            ct.ThrowIfCancellationRequested();
            var diff = await graph.ReplaceEdgesAsync(gone.OrgId, gone.Origin, gone.SourcePath, [], [], [], ctx, ct)
                .ConfigureAwait(false);
            wrote |= diff.NodeAttrsChanged > 0;
            orgs.Add(gone.OrgId);
            said.Add(
                $"commit overlay: {gone.SourcePath["git:".Length..]}: no longer a configured repository; its commit dates are removed");
        }

        return new CommitOverlayRun(wrote, [.. orgs.Order()], said,
            slots.Sum(s => s.Attrs?.Count(a => a.Node.Kind == NodeKinds.File) ?? 0));
    }
}