using System.Diagnostics;

namespace AgentsHub.EndToEnd.Tests;

public abstract class CliTestBase : IAsyncDisposable
{
    /// <summary>The CLI's <c>LOCALAPPDATA</c> (project cache, queue).</summary>
    private readonly string _localAppData =
        Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(_localAppData))
            Directory.Delete(_localAppData, true);
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    private protected static (int, string) Ok((int Exit, string Out, string Error) r)
    {
        return r.Exit == 0 ? (r.Exit, r.Out) : (r.Exit, r.Error);
    }

    private protected Task<(int Exit, string Out, string Error)> AghubAsync(string pipeName, params string[] args)
    {
        return AghubInAsync(pipeName, TestHub.RepoPath, args);
    }

    /// <summary>As <see cref="AghubAsync" />, through the built executable.</summary>
    private protected Task<(int Exit, string Out, string Error)> AghubExeAsync(string pipeName, params string[] args)
    {
        return AghubRunner.RunAsync(Info(pipeName, TestHub.RepoPath, args));
    }

    /// <summary>With another cwd; null passes none (the args carry it).</summary>
    private protected Task<(int Exit, string Out, string Error)> AghubInAsync(string pipeName, string? cwd,
        params string[] args)
    {
        return AghubRunner.RunHereAsync(Info(pipeName, cwd, args));
    }

    private ProcessStartInfo Info(string pipeName, string? cwd, string[] args)
    {
        var info = AghubRunner.Info(pipeName, _localAppData);
        foreach (var a in args)
            info.ArgumentList.Add(a);
        if (cwd is not null)
        {
            info.ArgumentList.Add("--cwd");
            info.ArgumentList.Add(cwd);
        }

        info.Environment["CLAUDE_CODE_SESSION_ID"] = "e2e-session";
        info.Environment["AI_AGENT"] = "e2e-agent";
        return info;
    }
}
