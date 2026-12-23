using System.Text.Json.Nodes;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>A settings hook's scope (user, project, local, managed, unknown) is read from the file's path alone.</summary>
public sealed class SettingsHookScopeTests : IDisposable
{
    private const string Inline = """
                                  { "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "jq -r .reason" } ] } ] } }
                                  """;

    private readonly string _home = Path.Combine(Path.GetTempPath(), "hook-scope-" + Guid.NewGuid().ToString("N"));

    public SettingsHookScopeTests()
    {
        Directory.CreateDirectory(_home);
    }

    public void Dispose()
    {
        TempDirs.DeleteTree(_home);
    }

    private string Write(string relative)
    {
        var path = TextRefScan.NormalizePath(Path.Combine(_home, relative))!;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Inline);
        return path;
    }

    [Theory]
    [InlineData(".claude/settings.json", "user")]
    [InlineData("repo/.claude/settings.json", "project")]
    [InlineData("repo/.claude/settings.local.json", "local")]
    [InlineData("repo/docs/managed-settings.json", "unknown")] // the name alone, outside the system folder
    [InlineData("profile/settings.json", "unknown")] // a settings file outside any .claude folder
    [InlineData(".claude-personal/settings.json",
        "unknown")] // a CLAUDE_CONFIG_DIR profile: the path alone does not say it
    [InlineData(".claude/settings.local.json", "unknown")] // no documented scope for the user folder's local file
    [InlineData("repo/x.claude/settings.json", "unknown")]
    [InlineData("repo/.claude/hooks.json", "unknown")]
    public void SettingsRow_CarriesTheScopeOfItsFile(string relative, string scope)
    {
        var path = Write(relative);
        var setup = new HarnessSetup(new HarnessOptions(_home, SettingsFiles: [path]));
        _ = setup.Refresh();

        var result = new SettingsHooksParser(setup).Parse(new ParseInput(path, File.ReadAllText(path), 1));

        var row = Assert.Single(result.Attrs ?? []);
        Assert.Equal(scope, (string?)JsonNode.Parse(row.Json)!["scope"]);
    }

    [Theory]
    [InlineData("C:\\Users\\cafe", "C:/Users/cafe/.claude/settings.json", "user")]
    [InlineData("C:/Users/cafe/", "C:\\Users\\cafe\\.claude\\settings.json",
        "user")] // either separator, a trailing one
    [InlineData("C:/Users/cafe", "C:/Users/cafe/Projects/app/.claude/settings.json", "project")]
    [InlineData("C:/Users/cafe", "C:/Users/cafe/Projects/app/.claude/settings.local.json", "local")]
    [InlineData("C:/Users/cafe", "C:/Program Files/ClaudeCode/managed-settings.json", "managed")]
    [InlineData("C:/Users/cafe", "C:\\Program Files\\ClaudeCode\\managed-settings.d\\10-team.json",
        "managed")] // a drop-in
    [InlineData("/Users/cafe", "/Library/Application Support/ClaudeCode/managed-settings.json", "managed")]
    [InlineData("/home/cafe", "/etc/claude-code/managed-settings.json", "managed")]
    [InlineData("/home/cafe", "/etc/claude-code/managed-settings.d/policy.json", "managed")]
    [InlineData("C:/Users/cafe", "C:/ProgramData/ClaudeCode/managed-settings.json",
        "unknown")] // the legacy path Claude Code no longer reads
    [InlineData("C:/Users/cafe", "C:/Users/cafe/repo/docs/managed-settings.json", "unknown")]
    [InlineData("C:/Users/cafe", "C:/Users/cafe/repo/managed-settings.d/x.json", "unknown")]
    [InlineData("C:/Users/cafe", "C:/Program Files/ClaudeCode/managed-mcp.json", "unknown")] // no settings file
    [InlineData("C:/Users/cafe", "C:/Program Files/ClaudeCode/other/managed-settings.json", "unknown")]
    [InlineData("C:/Users/cafe", "C:/Users/cafe/x/../.claude/settings.json", "user")] // `..` resolved first
    [InlineData("C:/Users/cafe/./", "C:/Users/cafe/x/./../.claude/settings.local.json", "unknown")]
    [InlineData("C:/Users/cafe", "C:/Users/cafe/../cafe/repo/.claude/settings.local.json", "local")]
    [InlineData("C:/Users/x/..", "C:/Users/.claude/settings.json", "user")]
    [InlineData("C:/Users/cafe", "C:/Program Files/ClaudeCode/x/../managed-settings.json", "managed")]
    [InlineData("C:/Users/cafe", "C:/Users/other/.claude/settings.json",
        "project")] // another home's folder is a project folder to this one
    [InlineData("C:/Users/cafe", "C:/Users/cafe/settings.json", "unknown")]
    public void ScopeOf_ReadsThePathOnly(string home, string path, string scope)
    {
        Assert.Equal(scope, SettingsHooksParser.ScopeOf(path, home));
    }

    [Fact]
    public void ScopeOf_FolderCase_FollowsThePlatform()
    {
        var scope = SettingsHooksParser.ScopeOf("C:/Users/cafe/.CLAUDE/Settings.json", "C:/Users/cafe");
        Assert.Equal(OperatingSystem.IsWindows() ? "user" : "unknown", scope);
    }
}
