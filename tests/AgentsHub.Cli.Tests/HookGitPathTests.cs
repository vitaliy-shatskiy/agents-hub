using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>The session-start hook runs git by the full path PATH gives: a bare name searches the working directory first, so a planted <c>git.exe</c> would run.</summary>
public sealed class HookGitPathTests : IDisposable
{
    private static readonly string Exe = OperatingSystem.IsWindows() ? "git.exe" : "git";

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-gitpath-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Fact]
    public async Task SessionStart_GitPlantedInTheWorkingDirectory_RunsTheGitOfPath()
    {
        var repo = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(_root, "bin")).FullName;
        await File.WriteAllTextAsync(Path.Combine(repo, Exe), "", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(bin, Exe), "", TestContext.Current.CancellationToken);
        var relative = "aghub-planted-" + Guid.NewGuid().ToString("N");
        var planted = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, relative)).FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(planted, Exe), "", TestContext.Current.CancellationToken);
            var hub = new FakeHub();
            hub.Env["PATH"] = string.Join(Path.PathSeparator, ".", relative, bin);
            var started = new List<string>();

            await SessionStartAsync(hub, repo, (info, _) =>
            {
                started.Add(info.FileName);
                return Task.FromResult(new ProcessRun(0, ""));
            });

            Assert.Equal([Path.Combine(bin, Exe)], started);
        }
        finally
        {
            TempDirs.DeleteTree(planted);
        }
    }

    [Fact]
    public async Task SessionStart_NoGitOnPath_NothingStarted_AsAGitThatDoesNotStart()
    {
        var repo = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
        var empty = Directory.CreateDirectory(Path.Combine(_root, "empty")).FullName;
        var withGit = Directory.CreateDirectory(Path.Combine(_root, "with-git")).FullName;
        await File.WriteAllTextAsync(Path.Combine(withGit, Exe), "", TestContext.Current.CancellationToken);
        var noGit = new FakeHub();
        noGit.Env["PATH"] = empty;
        var failing = new FakeHub();
        failing.Env["PATH"] = withGit;
        var starts = 0;

        var withoutGit = await SessionStartAsync(noGit, repo, (_, _) =>
        {
            starts++;
            return Task.FromResult(new ProcessRun(0, ""));
        });
        var gitFails = await SessionStartAsync(failing, repo,
            (_, _) => throw new Win32Exception(2, "The system cannot find the file specified."));

        Assert.Equal(0, starts);
        Assert.Empty(noGit.One<SessionStartRequest>("SessionStart").Worktrees);
        Assert.Equal(gitFails, withoutGit);
        Assert.Equal(failing.Calls.Select(c => c.Rpc), noGit.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
    }

    private static async Task<(string Out, string Error)> SessionStartAsync(FakeHub hub, string cwd,
        Func<ProcessStartInfo, CancellationToken, Task<ProcessRun>> runProcess)
    {
        await using var output = new StringWriter();
        await using var error = new StringWriter();
        var host = new HookHost(output, error, n => hub.Env.GetValueOrDefault(n), () => hub) { RunProcess = runProcess };
        var stdin = JsonSerializer.Serialize(new
        { session_id = "git-path-session", cwd, hook_event_name = "SessionStart", source = "startup" });
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(stdin));

        await HookCommand.RunAsync(["session-start"], input, host, TestContext.Current.CancellationToken);

        return (output.ToString(), error.ToString());
    }
}
