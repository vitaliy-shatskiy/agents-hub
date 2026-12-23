using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// planned: what the planned file lists and the code does not hold yet. A node whose builtBy matches is not emitted
/// and its edges move to the built project. An edge with an unknown end is dropped.
/// </summary>
public sealed class PlannedParser(ProjectSetup setup) : IGraphParser
{
    public string Name => "planned";

    public bool Accepts(string path)
    {
        return setup.Options.PlannedFile is { } f && HarnessText.IsOneOf(path, [f]);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(input.Text);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"{input.Path}: not valid JSON: {ex.Message}", ex);
        }

        if (root is not JsonObject doc)
            throw new FormatException($"{input.Path}: the planned file is no JSON object");
        var projectKey = Path.GetFileNameWithoutExtension(HarnessText.FileNameOf(input.Path));
        var catalog = setup.Catalog;
        // one repository only: the planned file is about its own
        var built = OwnRepo(setup, input.Path) is { } own
            ? new List<(string Repo, RepoFacts Facts)> { (own, catalog.For(own)) }
            : [];
        var file = HarnessText.FileOf(input);
        var hits = new List<Hit>();
        var attrs = new List<NodeAttrDraft>();
        var nodes = new Dictionary<string, NodeDraft>(StringComparer.Ordinal);
        var remap = new Dictionary<string, NodeDraft>(StringComparer.Ordinal);
        foreach (var sub in (doc["subgroups"] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var n in (sub["nodes"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var id = n["id"]?.GetValue<string>();
                if (string.IsNullOrEmpty(id))
                    continue;
                var keys = n["builtBy"] switch
                {
                    JsonArray a => a.Select(x => x?.GetValue<string>()).OfType<string>().ToList(),
                    JsonValue v when v.TryGetValue<string>(out var s) => [s],
                    _ => []
                };
                if (BuiltBy(keys, built) is { } by)
                {
                    remap[id] = by;
                    continue;
                }

                var c4 = n["c4"]?.GetValue<string>();
                var kind = c4 switch
                {
                    "external" => NodeKinds.System,
                    "container" or "store" => NodeKinds.Container,
                    _ => NodeKinds.Component
                };
                var node = new NodeDraft(new NodeRef(kind, $"{projectKey}:{id}"), n["label"]?.GetValue<string>() ?? id);
                nodes[id] = node;
                hits.Add(new Hit(file, node, EdgeKinds.Implements, null));
                var attr = new JsonObject { ["planned"] = true, ["projectKey"] = projectKey };
                if (keys.Count > 0)
                    attr["builtBy"] = new JsonArray([.. keys.Select(k => (JsonNode)k)]);
                if (c4 is not null)
                    attr["c4"] = c4;
                attrs.Add(new NodeAttrDraft(node.Ref, attr.ToJsonString()));
            }

        var edges = new List<EdgeDraft>();
        foreach (var e in (doc["edges"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var from = End(e["from"]?.GetValue<string>(), nodes, remap, built);
            var to = End(e["to"]?.GetValue<string>(), nodes, remap, built);
            if (from is null || to is null || from.Ref == to.Ref ||
                edges.Exists(x => x.From == from.Ref && x.To == to.Ref))
                continue;
            var label = e["label"]?.GetValue<string>();
            var a = new JsonObject { ["planned"] = true };
            if (label is not null)
                a["label"] = label;
            edges.Add(new EdgeDraft(from.Ref, EdgeKinds.References, to.Ref, Attrs: a.ToJsonString()));
        }

        var result = Hits.Collect(hits);
        return new ParseResult(result.Nodes, [.. result.Edges, .. edges], attrs);
    }

    /// <summary>The built node a builtBy names; null while nothing is built.</summary>
    private NodeDraft? BuiltBy(List<string> keys, List<(string Repo, RepoFacts Facts)> built)
    {
        foreach (var k in keys)
            foreach (var (repo, facts) in built)
            {
                if (facts.Projects.FirstOrDefault(p => p.Name == k) is { } p)
                    return ProjectText.ProjectNode(p.Csproj, repo, setup.Options);
                if (k.IndexOfAny(['/', '\\', '*', '?']) < 0)
                    continue;
                var re = Glob(k);
                var f = facts.Files.Order(StringComparer.Ordinal)
                    .FirstOrDefault(x => x.Length > repo.Length && re.IsMatch(x[(repo.Length + 1)..]));
                if (f is null)
                    continue;
                return facts.OwnerOf(f) is { } owner
                    ? ProjectText.ProjectNode(owner.Csproj, repo, setup.Options)
                    : new NodeDraft(new NodeRef(NodeKinds.File, f), HarnessText.FileNameOf(f));
            }

        return null;
    }

    private NodeDraft? End(string? id, Dictionary<string, NodeDraft> nodes, Dictionary<string, NodeDraft> remap,
        List<(string Repo, RepoFacts Facts)> built)
    {
        if (id is null)
            return null;
        if (nodes.TryGetValue(id, out var n) || remap.TryGetValue(id, out n))
            return n;
        if (id.StartsWith("hub:proj:", StringComparison.Ordinal))
            foreach (var (repo, facts) in built)
                if (facts.Projects.FirstOrDefault(p => p.Name == id["hub:proj:".Length..]) is { } p)
                    return ProjectText.ProjectNode(p.Csproj, repo, setup.Options);
        return null;
    }

    /// <summary>
    /// The one repository a declared file describes: the declared root, else the one holding the file, else the only
    /// configured one; otherwise null.
    /// </summary>
    internal static string? OwnRepo(ProjectSetup setup, string file)
    {
        var own = OwnRepoOf(setup.Catalog.Repos, setup.Options.Root, file);
        // a declared root that is no configured repository is asked of the catalog, so the miss is told in the
        // run's notes
        if (own is null && setup.Options.Root is { } root)
            _ = setup.Catalog.For(Path.GetFullPath(root));
        return own;
    }

    /// <summary>The same rule over repository keys; no disk is read.</summary>
    internal static string? OwnRepoOf(IReadOnlyCollection<string> repos, string? declaredRoot, string file)
    {
        if (declaredRoot is { } root)
        {
            var r = HarnessText.Norm(Path.GetFullPath(root)).TrimEnd('/');
            return repos.FirstOrDefault(x => string.Equals(x, r, HarnessText.PathComparison));
        }

        var f = HarnessText.Norm(file);
        return repos.Where(x => f.StartsWith(x + "/", HarnessText.PathComparison)).OrderByDescending(x => x.Length)
                   .FirstOrDefault()
               ?? (repos.Count == 1 ? repos.First() : null);
    }

    /// <summary>A glob: ** any path, * within a folder, ? one character, case-insensitive.</summary>
    private static Regex Glob(string g)
    {
        var s = Regex.Escape(g.Replace('\\', '/')).Replace(@"\*\*/", "\0", StringComparison.Ordinal)
            .Replace(@"\*\*", "\0", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal).Replace(@"\?", "[^/]", StringComparison.Ordinal)
            .Replace("\0", ".*", StringComparison.Ordinal);
        return new Regex("^" + s + "$", RegexOptions.IgnoreCase, Regex.InfiniteMatchTimeout);
    }
}