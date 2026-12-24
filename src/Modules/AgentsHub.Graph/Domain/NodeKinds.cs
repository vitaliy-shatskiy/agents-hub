using System.Reflection;

namespace AgentsHub.Graph.Domain;

/// <summary>The node kinds, lower-kebab; new kinds are added here, never typed ad hoc.</summary>
public static class NodeKinds
{
    public const string Task = "task";
    public const string Fact = "fact";
    public const string Card = "card";

    /// <summary>A [[slug]] no card answers (D94).</summary>
    public const string CardRef = "card-ref";

    public const string File = "file";
    public const string Commit = "commit";
    public const string Project = "project";
    public const string Repo = "repo";
    public const string Hook = "hook";
    public const string Skill = "skill";
    public const string Agent = "agent";
    public const string Rule = "rule";
    public const string Script = "script";
    /// <summary>
    ///     A configuration file of the Claude Code setup: settings, a hook manifest, an MCP configuration.
    /// </summary>
    public const string Config = "config";

    /// <summary>A Claude Code slash command (commands/*.md); no origin writes one yet.</summary>
    public const string Command = "command";
    public const string McpServer = "mcp-server";
    public const string ClaudeMd = "claude-md";
    public const string Doc = "doc";
    public const string Decision = "decision";
    public const string SolutionProject = "solution-project";
    public const string Rpc = "rpc";
    public const string CliVerb = "cli-verb";
    public const string Table = "table";
    public const string Package = "package";
    public const string HookVerb = "hook-verb";
    public const string Guard = "guard";
    public const string TestProject = "test-project";

    /// <summary>A Claude Code built-in tool named in an agent's tools list.</summary>
    public const string Tool = "tool";

    /// <summary>The model an agent pins (inherit when none): a node, so agents can point at it.</summary>
    public const string Model = "model";

    public const string System = "system";

    /// <summary>A C4 container: a process, a store or an endpoint of a system.</summary>
    public const string Container = "container";

    public const string Component = "component";

    /// <summary>A dynamic scenario: a named sequence of steps between nodes.</summary>
    public const string Scenario = "scenario";

    /// <summary>A Windows service an install script declares or the probe observes.</summary>
    public const string Service = "service";

    public const string Account = "account";

    public const string Directory = "directory";

    /// <summary>A pipe, port or URL a deployment listens on.</summary>
    public const string Endpoint = "endpoint";

    public const string RegistryKey = "registry-key";

    /// <summary>A searchable section of a past session's text; not a live session.</summary>
    public const string SessionSummary = "session-summary";

    /// <summary>Every kind of this class: the graph refuses any other.</summary>
    public static IReadOnlySet<string> All { get; } = typeof(NodeKinds)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToHashSet(StringComparer.Ordinal);
}
