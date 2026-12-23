using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.Harness;

/// <summary>
/// configs: a settings.json, hook manifest or MCP configuration implements a config node. A missing configured
/// file is a catalog problem, never a silently empty group.
/// </summary>
public sealed class ConfigsParser(HarnessSetup setup) : IGraphParser
{
    private readonly McpConfigParser _mcp = new(setup);

    public string Name => "configs";

    public bool Accepts(string path)
    {
        var o = setup.Options;
        return HarnessText.IsOneOf(path, o.SettingsFiles) || HarnessText.IsOneOf(path, o.HookManifests) ||
               _mcp.Accepts(path);
    }

    /// <exception cref="FormatException">The file is no JSON object: its slot keeps what it held.</exception>
    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        SettingsHooksParser.Json(HarnessText.TextOf(input), input.Path).Dispose();
        var path = HarnessText.Norm(input.Path);
        var config = new NodeDraft(new NodeRef(NodeKinds.Config, KeyOf(path)),
            $"{HarnessText.FileNameOf(HarnessText.DirectoryOf(path))}/{HarnessText.FileNameOf(path)}");
        return HarnessText.Collect([(HarnessText.FileOf(input), config, EdgeKinds.Implements, (int?)1)], config);
    }

    /// <summary>Never the end of the file's own key, or a question naming the path would be ambiguous.</summary>
    private string KeyOf(string path)
    {
        var home = HarnessText.Norm(setup.Options.Home).TrimEnd('/');
        return HarnessText.IsUnder(path, home) ? "~" + path[home.Length..] : path + "@config";
    }
}
