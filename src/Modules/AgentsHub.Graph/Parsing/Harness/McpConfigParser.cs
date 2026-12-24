using System.Text.Json;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.Harness;

/// <summary>
/// mcp-config: the servers of an MCP file or of a project's or plugin's root .mcp.json, keyed as their tools name
/// them. A server's command, arguments, environment and headers are never read: they can carry credentials.
/// A file that is not shaped so throws FormatException.
/// </summary>
public sealed class McpConfigParser(HarnessSetup setup) : IGraphParser
{
    private const string ProjectFile = ".mcp.json";

    public string Name => "mcp-config";

    public bool Accepts(string path)
    {
        return HarnessText.IsOneOf(path, setup.Options.McpConfigFiles) || ProjectOf(path) is not null ||
               PluginOf(path) is not null;
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var file = HarnessText.FileOf(input);
        var plugin = HarnessText.IsOneOf(input.Path, setup.Options.McpConfigFiles) ? null : PluginOf(input.Path);
        var root = plugin is null && !HarnessText.IsOneOf(input.Path, setup.Options.McpConfigFiles)
            ? ProjectOf(input.Path)
            : null;
        var hits = new List<(NodeRef, NodeDraft, string, int?)>();
        foreach (var (name, project, line) in Servers(HarnessText.TextOf(input), input.Path))
        {
            var server = plugin is null
                ? new NodeDraft(new NodeRef(NodeKinds.McpServer, name), name)
                : new NodeDraft(new NodeRef(NodeKinds.McpServer, PluginServer(plugin.Name, name)),
                    $"{plugin.Name}:{name}");
            hits.Add((file, server, EdgeKinds.Implements, line));
            if ((project ?? root) is { } p)
                hits.Add((new NodeRef(NodeKinds.Repo, HarnessText.Norm(p)), server, EdgeKinds.References, line));
        }

        var result = HarnessText.Collect(hits);
        // a project's repo node is labelled with its folder's name
        var repos = result.Edges.Where(e => e.From.Kind == NodeKinds.Repo).Select(e => e.From).Distinct()
            .Select(r => new NodeDraft(r, HarnessText.FileNameOf(r.Key)));
        return result with { Nodes = [.. result.Nodes, .. repos] };
    }

    public static string PluginServer(string plugin, string server)
    {
        return $"plugin_{plugin}_{server}";
    }

    private string? ProjectOf(string path)
    {
        return HarnessText.FileNameOf(path) == ProjectFile
            ? setup.Options.ProjectRoots?.FirstOrDefault(r => HarnessText.IsDirectChildOf(path, r))
            : null;
    }

    private HarnessPlugin? PluginOf(string path)
    {
        return HarnessText.FileNameOf(path) == ProjectFile
            ? setup.Options.Plugins?.FirstOrDefault(p => HarnessText.IsDirectChildOf(path, p.Dir))
            : null;
    }

    /// <summary>The servers a file declares, with project (null = user scope or the file's own) and line.</summary>
    internal static IReadOnlyList<(string Name, string? Project, int? Line)> Servers(string text, string path)
    {
        using var doc = SettingsHooksParser.Json(text, path);
        var root = doc.RootElement;
        var result = new List<(string, string?, int?)>();
        var cursor = 0;
        var bare = !root.TryGetProperty("mcpServers", out _) &&
                   string.Equals(HarnessText.FileNameOf(path), ProjectFile, StringComparison.Ordinal);
        // document order, so each server's line is found after the previous one
        foreach (var p in root.EnumerateObject())
            if (p.Name == "mcpServers")
            {
                AddServers(p.Value, null, "mcpServers");
            }
            else if (p.Name == "projects")
            {
                if (p.Value.ValueKind != JsonValueKind.Object)
                    throw new FormatException($"{path}: 'projects' is a {p.Value.ValueKind}, not an object");
                foreach (var project in p.Value.EnumerateObject())
                    if (project.Value.ValueKind == JsonValueKind.Object &&
                        project.Value.TryGetProperty("mcpServers", out var servers))
                        AddServers(servers, project.Name, $"projects.{project.Name}.mcpServers");
            }
            else if (bare && p.Value.ValueKind == JsonValueKind.Object)
            {
                result.Add((p.Name, null, HarnessText.LineOfRaw(text, p.Value.GetRawText(), ref cursor, p.Name)));
            }

        return result;

        void AddServers(JsonElement servers, string? project, string where)
        {
            if (servers.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{path}: '{where}' is a {servers.ValueKind}, not an object of servers");
            foreach (var s in servers.EnumerateObject())
                result.Add((s.Name, project, HarnessText.LineOfRaw(text, s.Value.GetRawText(), ref cursor, s.Name)));
        }
    }
}