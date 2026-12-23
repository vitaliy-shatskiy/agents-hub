using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Runs the built <c>aghub</c> executable windowless and collects its exit code and output.</summary>
public static class AghubRunner
{
    /// <summary><c>aghub.exe</c> in the CLI project's output for this test build's configuration.</summary>
    public static readonly string Exe = Path.Combine(RepoRoot.Find(), "src", "AgentsHub.Cli", "bin",
        Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)))!,
        "net11.0", "aghub.exe");

    /// <summary>
    ///     A start info for <see cref="Exe" /> with redirected UTF-8 output and no inherited queue or cache location: the
    ///     caller sets
    ///     <c>LOCALAPPDATA</c> (and with it the queue and the project cache) to a test directory.
    /// </summary>
    public static ProcessStartInfo Info(string pipeName, string localAppData)
    {
        var info = new ProcessStartInfo(Exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        info.Environment["AGHUB_PIPE"] = pipeName;
        info.Environment["LOCALAPPDATA"] = localAppData;
        // the CLI's calls wait the hang guard here, not the product's 5 s, so a busy machine does not fail them
        info.Environment["AGHUB_CALL_DEADLINE_SECONDS"] =
            TestTimeouts.Hang.TotalSeconds.ToString(CultureInfo.InvariantCulture);
        info.Environment.Remove("AGHUB_QUEUE_DIR");
        info.Environment.Remove("CLAUDE_CONFIG_DIR");
        return info;
    }

    /// <summary>
    ///     Runs <paramref name="info" /> to its exit; <paramref name="stdin" />, when given, is written as UTF-8 and the
    ///     input then closed.
    /// </summary>
    public static async Task<(int Exit, string Out, string Error)> RunAsync(ProcessStartInfo info, string? stdin = null)
    {
        if (stdin is not null)
        {
            info.RedirectStandardInput = true;
            info.StandardInputEncoding = new UTF8Encoding(false);
        }

        using var p = Process.Start(info) ?? throw new InvalidOperationException($"{info.FileName} did not start");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TestTimeouts.ProcessHang);
        var stdout = p.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = p.StandardError.ReadToEndAsync(timeout.Token);
        if (stdin is not null)
        {
            await p.StandardInput.WriteAsync(stdin);
            p.StandardInput.Close();
        }

        try
        {
            await p.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            p.Kill(true);
            throw;
        }

        return (p.ExitCode, await stdout, HookStderr.WithoutJournalCap(await stderr));
    }
}
