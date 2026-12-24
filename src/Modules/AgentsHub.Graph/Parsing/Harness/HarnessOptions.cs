namespace AgentsHub.Graph.Parsing.Harness;

/// <summary>
/// Where the machine's Claude Code setup lives (D84): the parsers name no file, hook, skill or project of their
/// own. Paths take either separator and compare normalised, case-insensitively on Windows.
/// </summary>
/// <param name="Home">What ~, $HOME and %USERPROFILE% stand for.</param>
/// <param name="ToolsRoot">The tools tree bare script names are looked up in; null = none.</param>
/// <param name="SharedTier">A tier folder of the tools tree searched after it; no default.</param>
/// <param name="SettingsFiles">The settings.json files whose hooks section wires hooks.</param>
/// <param name="HookManifests">The hook host's manifests.</param>
/// <param name="Host">How settings.json calls the hook host; null = no host.</param>
/// <param name="ScriptRoots">More trees whose scripts are read and referenced.</param>
/// <param name="SkillRoots">Directories with one folder per skill.</param>
/// <param name="AgentRoots">Directories with one .md file per agent.</param>
/// <param name="AgentKindWords">Other words this machine uses for "agent".</param>
/// <param name="RuleRoots">Directories with one .md file per rule.</param>
/// <param name="RuleRegistry">The rule registry; null = none.</param>
/// <param name="McpConfigFiles">MCP configurations read besides .mcp.json files.</param>
/// <param name="ProjectRoots">Repositories whose root .mcp.json declares servers.</param>
/// <param name="Plugins">Installed plugins whose root .mcp.json declares servers.</param>
public sealed record HarnessOptions(
    string Home,
    string? ToolsRoot = null,
    string? SharedTier = null,
    IReadOnlyList<string>? SettingsFiles = null,
    IReadOnlyList<string>? HookManifests = null,
    HookHostShape? Host = null,
    IReadOnlyList<string>? ScriptRoots = null,
    IReadOnlyList<string>? SkillRoots = null,
    IReadOnlyList<string>? AgentRoots = null,
    IReadOnlyList<string>? AgentKindWords = null,
    IReadOnlyList<string>? RuleRoots = null,
    string? RuleRegistry = null,
    IReadOnlyList<string>? McpConfigFiles = null,
    IReadOnlyList<string>? ProjectRoots = null,
    IReadOnlyList<HarnessPlugin>? Plugins = null);

public sealed record HarnessPlugin(string Name, string Dir);

/// <summary>
/// How settings.json calls the hook host: the words before a hook id, a whole event and its members, the host's
/// executable and wrapper name prefixes.
/// </summary>
public sealed record HookHostShape(
    string? Run = null,
    string? Event = null,
    string? Member = null,
    string? Exe = null,
    IReadOnlyList<string>? Wrappers = null);