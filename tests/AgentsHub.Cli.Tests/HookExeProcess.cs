using System.Diagnostics;
using System.Text;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>Runs the published aghub-hook.exe as Claude Code does. The environment is this process's with the hub's variables applied (null removes one), so the test session's id, config directory and agent name do not reach the hook.</summary>
public static class HookExeProcess
{
    public static readonly TimeSpan Cap = TestTimeouts.Hang;

    public static string Exe => Path.Combine(AppContext.BaseDirectory, "aghub-hook", "aghub-hook.exe");

    /// <summary>
    ///     A freshly published exe's first start (the virus scan of a new file, a cold disk) can take longer than a verb's
    ///     whole 300 ms budget; the installed exe never pays it per event. <see cref="HookExeFirstStart" /> pays it once,
    ///     with one `contract` run, before the first case of <see cref="HookExeRunsAlone" />.
    /// </summary>
    internal static Task WarmUpAsync()
    {
        return StartAsync([HookContract.Verb], "", [], AppContext.BaseDirectory, false);
    }

    /// <param name="closeStdout">
    ///     Close the reading end of stdout before the event is sent. Windows drops the exe's writes to it without
    ///     an error, so this reaches no fault path of the exe (its catch-all is reached through the test seam,
    ///     AGHUB_HOOK_TEST_FAULT).
    /// </param>
    public static async Task<HookExeResult> RunAsync(IReadOnlyList<string> args, string stdin,
        IEnumerable<KeyValuePair<string, string?>> env, string workDir,
        bool closeStdout = false)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(env);
        Assert.True(File.Exists(Exe), $"{Exe} was not published by the test build");
        return await StartAsync(args, stdin, env, workDir, closeStdout);
    }

    private static async Task<HookExeResult> StartAsync(IReadOnlyList<string> args, string stdin,
        IEnumerable<KeyValuePair<string, string?>> env, string workDir,
        bool closeStdout)
    {
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(Exe)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
            WorkingDirectory = workDir
        };
        foreach (var a in args)
            start.ArgumentList.Add(a);
        start.Environment.Remove(HookTrace.Variable);
        foreach (var (name, value) in env)
            if (value is null)
                start.Environment.Remove(name);
            else
                start.Environment[name] = value;

        using var process = Process.Start(start)!;
        if (closeStdout)
            process.StandardOutput.Dispose();
        var stdout = closeStdout ? Task.FromResult("") : process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(stdin);
        process.StandardInput.Close();
        using var cap = new CancellationTokenSource(Cap);
        var killed = false;
        try
        {
            await process.WaitForExitAsync(cap.Token);
        }
        catch (OperationCanceledException) when (cap.IsCancellationRequested)
        {
            killed = true;
            process.Kill(true);
            await process.WaitForExitAsync(CancellationToken.None);
        }

        return new HookExeResult(process.ExitCode, await stdout, HookStderr.WithoutJournalCap(await stderr), killed,
            process.ExitTime - process.StartTime);
    }

    public static IDictionary<string, string?> Env(FakeHub hub, string pipeName)
    {
        ArgumentNullException.ThrowIfNull(hub);
        return new Dictionary<string, string?>(hub.Env, StringComparer.OrdinalIgnoreCase)
        { [HubClient.PipeVariable] = pipeName };
    }
}