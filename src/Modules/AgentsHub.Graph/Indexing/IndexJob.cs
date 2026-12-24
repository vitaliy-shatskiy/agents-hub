using System.Text.Json;
using System.Text.Json.Serialization;
using AgentsHub.Scheduling;
using AgentsHub.Storage;

namespace AgentsHub.Graph.Indexing;

/// <summary>
/// The index job: a full Indexer run. Arguments: none for the configured roots, a JSON list of roots, or
/// {"roots": [...], "force": true}. A root in the arguments must lie under a configured one: no argument makes the
/// hub walk a tree its configuration does not name.
/// </summary>
public sealed class IndexJob(IIndexer indexer, Func<IReadOnlyList<IndexRoot>> roots) : IJobRunner
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // a misspelt key fails the run instead of quietly indexing every configured root
    private static readonly JsonSerializerOptions Strict =
        new(Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public string Kind => "index";

    public async Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        IReadOnlyList<IndexRoot> list;
        bool force;
        try
        {
            (list, force) = Parse(argsJson);
        }
        catch (JsonException ex)
        {
            return new JobOutcome(false, $"bad arguments: {ex.Message}");
        }

        if (list.Any(r => r is null || string.IsNullOrWhiteSpace(r.Path) || r.OrgId <= 0))
            return new JobOutcome(false, "bad arguments: every root needs a path and an orgId");
        var configured = roots();
        var allowed = configured.Select(r => PathKeys.Canonical(Path.GetFullPath(r.Path))).OfType<string>().ToList();
        foreach (var path in list.Select(root => root.Path))
        {
            var key = Path.IsPathFullyQualified(path) ? PathKeys.Canonical(Path.GetFullPath(path)) : null;
            if (key is null || !allowed.Any(a =>
                    string.Equals(key, a, PathKeys.Comparison) ||
                    key.StartsWith(a.TrimEnd('/') + "/", PathKeys.Comparison)))
                return new JobOutcome(false,
                    $"bad arguments: root '{path}' is not a configured index root, nor under one");
        }

        if (list.Count == 0)
            list = configured;
        var run = await indexer.IndexAsync(new IndexRequest(list, Force: force), ChangeContext.Hub, ct)
            .ConfigureAwait(false);
        var detail =
            $"{run.Files} files, +{run.EdgesAdded}/-{run.EdgesRemoved} edges, {run.ChangedSources.Count} sources changed, "
            + $"{run.DriftedEdges} edges drifted, {run.UnknownSources} sources unreachable, {run.DeferredSources} deferred, {run.Errors.Count} errors";
        return new JobOutcome(run.Errors.Count == 0, run.Errors.Count == 0 ? detail : detail + ": " + run.Errors[0]);
    }

    private static (IReadOnlyList<IndexRoot> Roots, bool Force) Parse(string? argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
            return ([], false);
        using var doc = JsonDocument.Parse(argsJson);
        return doc.RootElement.ValueKind switch
        {
            JsonValueKind.Object when doc.RootElement.Deserialize<IndexArgs>(Strict) is { } a => (a.Roots ?? [], a.Force),
            JsonValueKind.Null => ([], false),
            _ => (doc.RootElement.Deserialize<List<IndexRoot>>(Web) ?? [], false)
        };
    }

    private sealed record IndexArgs(List<IndexRoot>? Roots, bool Force);
}