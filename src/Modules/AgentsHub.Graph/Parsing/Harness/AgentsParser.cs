using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.Harness;

/// <summary>
/// agents: an .md file in an agent root implements its agent node (front matter name, else file name), names what
/// its text states and references its tools: and model:. An unclosed front matter throws FormatException.
/// </summary>
public sealed partial class AgentsParser(HarnessSetup setup) : IGraphParser
{
    public string Name => "agents";

    public bool Accepts(string path)
    {
        return path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
               setup.Options.AgentRoots?.Any(r => HarnessText.IsDirectChildOf(path, r)) == true;
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        var fm = HarnessText.FrontMatter(text, input.Path);
        var file = HarnessText.FileNameOf(input.Path);
        var name = fm.TryGetValue("name", out var n) && n.Length > 0 ? n : file[..file.LastIndexOf('.', StringComparison.Ordinal)];
        var agent = new NodeDraft(new NodeRef(NodeKinds.Agent, name), name);
        var hits = new List<(NodeRef, NodeDraft, string, int?)>
            { (HarnessText.FileOf(input), agent, EdgeKinds.Implements, 1) };
        hits.AddRange(
            HarnessText.MarkdownRefs(text, input.Path, setup).Select(r => (agent.Ref, r.Node, r.Kind, r.Line)));
        var toolsLine = LineOfKey(text, "tools");
        foreach (var tool in ToolList(fm.GetValueOrDefault("tools")))
        {
            if (HarnessText.McpServerOf(tool) is { } server)
            {
                if (setup.Catalog.McpServers.Contains(server))
                    hits.Add((agent.Ref, new NodeDraft(new NodeRef(NodeKinds.McpServer, server), server),
                        EdgeKinds.References, toolsLine));
                continue;
            }

            if (ToolName().IsMatch(tool))
                hits.Add((agent.Ref, new NodeDraft(new NodeRef(NodeKinds.Tool, tool), tool), EdgeKinds.References,
                    toolsLine));
        }

        var model = fm.TryGetValue("model", out var m) && m.Length > 0 ? m : "inherit";
        hits.Add((agent.Ref, new NodeDraft(new NodeRef(NodeKinds.Model, model), model), EdgeKinds.References,
            LineOfKey(text, "model")));
        return HarnessText.Collect(hits);
    }

    [GeneratedRegex(@"^[A-Za-z][\w-]*$")]
    private static partial Regex ToolName();

    /// <summary>Comma-separated, a (...) argument dropped.</summary>
    private static IEnumerable<string> ToolList(string? tools)
    {
        return (tools ?? "").Split(',').Select(t => t.Trim()).Select(t =>
                t.Contains('(', StringComparison.Ordinal) ? t[..t.IndexOf('(', StringComparison.Ordinal)] : t)
            .Where(t => t.Length > 0);
    }

    /// <summary>The line of a front matter key, or null; a body line is no front matter.</summary>
    private static int? LineOfKey(string text, string key)
    {
        var m = new Regex("^" + key + @":", RegexOptions.Multiline, Regex.InfiniteMatchTimeout).Match(text, 0,
            HarnessText.FrontMatterEnd(text));
        return m.Success ? HarnessText.LineOf(text, m.Index) : null;
    }
}