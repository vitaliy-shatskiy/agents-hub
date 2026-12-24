using System.Globalization;
using AgentsHub.Atlas.Domain;
using AgentsHub.Atlas.Overlay;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Scheduling;
using AgentsHub.Storage;

namespace AgentsHub.Atlas;

/// <summary>
/// The atlas-refresh job (D84-D86): an index run over the Atlas's trees and configured files, then the commit
/// overlay (D183). Any index error or catalog or configuration problem fails the run, so a broken setup is never
/// silent; an overlay failure is only a note. A missing tree is not walked, so its edges stay.
/// A run that wrote anything is a generation.
/// </summary>
public sealed class AtlasRefreshJob(
    IIndexer indexer,
    AtlasSources sources,
    AtlasGenerations? generations = null,
    CommitCounts? commits = null,
    IGraphService? graph = null) : IJobRunner
{
    /// <summary>How many errors and problems the outcome's detail names; the rest are counted.</summary>
    public const int Named = 5;

    private readonly IIndexer _indexer = indexer ?? throw new ArgumentNullException(nameof(indexer));
    private readonly AtlasSources _sources = sources ?? throw new ArgumentNullException(nameof(sources));

    public string Kind => "atlas-refresh";

    public async Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        if (!NoArgs(argsJson))
            return new JobOutcome(false,
                "bad arguments: atlas-refresh takes none (its trees come from the configuration)");
        // a missing tree is already a catalog problem
        var roots = _sources.Roots.Where(r => Directory.Exists(r.Path)).ToList();
        var startedAt = generations?.Now() ?? default;
        var orgs = roots.Select(r => r.OrgId).Concat(_sources.Files?.Roots.Select(r => r.OrgId) ?? [])
            .Append(_sources.Options.HarnessOrgId).Where(o => o != 0).ToList();
        var progress = new IndexProgress();
        var prefixes = roots.Concat(_sources.Files?.Roots ?? []).Select(r => TextRefScan.NormalizePath(r.Path))
            .OfType<string>()
            .Select(k => k.TrimEnd('/') + "/").ToList();
        var runs = new List<IndexRun>();
        try
        {
            runs.Add(await _indexer.IndexAsync(new IndexRequest(roots, Progress: progress), ChangeContext.Hub, ct)
                .ConfigureAwait(false));
            if (_sources.Files is { } files)
                runs.Add(await _indexer.IndexAsync(files with { Progress = progress }, ChangeContext.Hub, ct)
                    .ConfigureAwait(false));
        }
        catch (Exception) when (generations is not null && progress.Wrote)
        {
            // failed or cancelled after it wrote: still a generation (D170 needs its end), with no number
            await generations
                .RecordAfterFailureAsync(AtlasGenerations.RefreshDraft(startedAt, orgs, null, 1, 0, ParserViews()),
                    ChangeContext.Hub)
                .ConfigureAwait(false);
            throw;
        }

        // after the trees: the overlay merges on project nodes this run just wrote
        var overlay = commits is not null && graph is not null
            ? await commits.WriteAsync(graph, ChangeContext.Hub, ct).ConfigureAwait(false)
            : null;
        if (overlay is not null)
            orgs = [.. orgs.Concat(overlay.Orgs).Distinct()];
        var errors = runs.SelectMany(r => r.Errors).ToList();
        var problems = CatalogProblems();
        var detail = string.Create(CultureInfo.InvariantCulture,
                         $"{runs.Sum(r => r.Files)} files, +{runs.Sum(r => r.EdgesAdded)}/-{runs.Sum(r => r.EdgesRemoved)} edges, "
                         + $"{runs.Sum(r => r.ChangedSources.Count)} sources changed, {runs.Sum(r => r.DriftedEdges)} edges drifted, {errors.Count} errors, "
                         + $"{problems.Count} catalog problems, {runs.Sum(r => r.Notes?.Count ?? 0) + (overlay?.Notes.Count ?? 0)} notes")
                     + OverlayDetail(overlay);
        // counts are checked too: an indexer may report its run without marking the progress
        if (generations is not null && RunWrote(progress, overlay, runs))
        {
            var totals = new AtlasOrgCounts(runs.Sum(r => r.Files), runs.Sum(r => r.EdgesAdded),
                runs.Sum(r => r.EdgesRemoved), 0, 0);
            // own problems only: the same run also fingerprints cited sources of every organisation
            var own = errors.Count(Own) + problems.Count;
            var notes = runs.SelectMany(r => r.Notes ?? []).Count(Own) + (overlay?.Notes.Count ?? 0);
            await generations.RecordRefreshAsync(startedAt, orgs, totals, own, notes, ChangeContext.Hub,
                    AtlasViews.Of(_sources.Parsers.Select(p => "parser:" + p.Name)
                        .Concat(overlay?.Wrote == true ? [CommitCounts.Origin] : [])))
                .ConfigureAwait(false);
        }

        var listed = problems.Concat(errors).ToList(); // a problem explains the errors it causes: named first

        bool Own(string line)
        {
            return prefixes.Any(p => line.StartsWith(p, PathKeys.Comparison)) || line.StartsWith(
                                                                                  _sources.Harness.Name + ": ",
                                                                                  StringComparison.Ordinal)
                                                                              || line.StartsWith(
                                                                                  _sources.Project.Name + ": ",
                                                                                  StringComparison.Ordinal);
        }

        if (listed.Count == 0)
            return new JobOutcome(true, detail);
        var more = listed.Count > Named
            ? string.Create(CultureInfo.InvariantCulture, $"; and {listed.Count - Named} more")
            : "";
        return new JobOutcome(false, detail + ": " + string.Join("; ", listed.Take(Named)) + more);
    }

    private static bool NoArgs(string? argsJson)
    {
        return string.IsNullOrWhiteSpace(argsJson) || argsJson.Trim() is "null" or "{}" or "[]";
    }

    private static bool RunWrote(IndexProgress progress, CommitOverlayRun? overlay, List<IndexRun> runs)
    {
        return progress.Wrote || overlay?.Wrote == true ||
               runs.Sum(r => r.EdgesAdded + r.EdgesRemoved + r.ChangedSources.Count) > 0;
    }

    private List<string> CatalogProblems()
    {
        var problems = new List<string>(_sources.Options.ConfigProblems ?? []);
        if (_sources.Harness.IsRead)
            problems.AddRange(_sources.Harness.Catalog.Problems.Select(p => $"{_sources.Harness.Name}: {p}"));
        else
            problems.Add(
                $"{_sources.Harness.Name}: never taken: the hub's Indexer was built without AtlasSources.Snapshots");
        if (_sources.Project.IsRead)
        {
            var catalog = _sources.Project.Catalog;
            problems.AddRange(catalog.Repos.Order(StringComparer.Ordinal).SelectMany(r => catalog.For(r).Problems)
                .Select(p => $"{_sources.Project.Name}: {p}"));
        }
        else
        {
            problems.Add(
                $"{_sources.Project.Name}: never taken: the hub's Indexer was built without AtlasSources.Snapshots");
        }

        return problems;
    }

    private IReadOnlyList<AtlasView> ParserViews()
    {
        return AtlasViews.Of(_sources.Parsers.Select(p => "parser:" + p.Name));
    }

    private static string CheckDetail(IReadOnlyList<AtlasSourceCheckView> checks)
    {
        return checks.Count == 0
            ? ""
            : string.Create(CultureInfo.InvariantCulture,
                $"; source checks: {checks.Count(c => string.Equals(c.Outcome, AtlasSourceCheck.Changed, StringComparison.Ordinal))} changed, " +
                $"{checks.Count(c => string.Equals(c.Outcome, AtlasSourceCheck.NotRun, StringComparison.Ordinal))} not run, of {checks.Count}");
    }

    private static string OverlayDetail(CommitOverlayRun? overlay)
    {
        return overlay is null
            ? ""
            : string.Create(CultureInfo.InvariantCulture, $"; commit overlay: {overlay.Files} files") +
              string.Concat(overlay.Notes.Select(n => "; " + n));
    }

    /// <summary>
    ///     For a hub that reads no Atlas sources itself: the commit overlay alone (D183); because says why.
    /// </summary>
    public static async Task<JobOutcome> CommitsOnlyAsync(CommitCounts commits, IGraphService graph,
        AtlasGenerations? generations, string because,
        CancellationToken ct, AtlasSourceChecks? checks = null)
    {
        ArgumentNullException.ThrowIfNull(commits);
        ArgumentNullException.ThrowIfNull(graph);
        var startedAt = generations?.Now() ?? default;
        var overlay = await commits.WriteAsync(graph, ChangeContext.Hub, ct).ConfigureAwait(false);
        if (generations is not null && overlay.Wrote)
            await generations
                .RecordRefreshAsync(startedAt, overlay.Orgs, AtlasOrgCounts.Zero, 0, overlay.Notes.Count,
                    ChangeContext.Hub, AtlasViews.Of([CommitCounts.Origin])).ConfigureAwait(false);
        var checkedViews = checks is null ? [] : await checks.CheckAsync(graph, ct).ConfigureAwait(false);
        return new JobOutcome(true, because + OverlayDetail(overlay) + CheckDetail(checkedViews));
    }
}