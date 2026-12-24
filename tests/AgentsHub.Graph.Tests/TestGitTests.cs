namespace AgentsHub.Graph.Tests;

/// <summary>A test's git never runs the machine's hooks or reads its config.</summary>
[Trait("Category", "Integration")]
public sealed class TestGitTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-test-git-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Theory]
    [InlineData("HOME")]
    [InlineData("GIT_CONFIG_SYSTEM")]
    public void Commit_MachineConfigNamesAHooksPath_HookNeverRuns(string source)
    {
        if (GitOnPath.Value is not { } git)
        {
            Assert.Skip("git is not installed here");
            return;
        }

        var hooks = Directory.CreateDirectory(Path.Combine(_root, "machine-hooks")).FullName;
        var marker = Path.Combine(_root, "hook-ran.txt");
        File.WriteAllText(Path.Combine(hooks, "pre-commit"),
            $"#!/bin/sh\necho ran > '{marker.Replace('\\', '/')}'\n");
        var home = Directory.CreateDirectory(Path.Combine(_root, "home")).FullName;
        var config = Path.Combine(home, ".gitconfig");
        File.WriteAllText(config, $"[core]\n\thooksPath = {hooks.Replace('\\', '/')}\n");
        // the system case gets an empty home, so the real global config (a higher level) cannot mask it
        var environment = string.Equals(source, "HOME", StringComparison.Ordinal)
            ? new Dictionary<string, string>(StringComparer.Ordinal) { ["HOME"] = home }
            : new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["GIT_CONFIG_SYSTEM"] = config,
                ["HOME"] = Directory.CreateDirectory(Path.Combine(_root, "empty-home")).FullName
            };
        var repo = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
        File.WriteAllText(Path.Combine(repo, "a.txt"), "a");

        foreach (var args in new[]
                 {
                     ["init", "-q"], ["add", "a.txt"],
                     new[] { "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "a" }
                 })
        {
            var (code, _, error) = TestGit.Run(git, repo, args, environment: environment);
            Assert.True(code == 0, $"git {string.Join(' ', args)}: {error}");
        }

        Assert.False(File.Exists(marker), $"the machine's pre-commit hook ran (config from {source})");
    }
}
