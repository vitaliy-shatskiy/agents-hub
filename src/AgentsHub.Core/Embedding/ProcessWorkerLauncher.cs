using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using AgentsHub.Search.Embeddings;
using AgentsHub.Storage;
using Microsoft.Win32.SafeHandles;

namespace AgentsHub.Core.Embedding;

/// <summary>
///     Starts the Indexer worker (D6) as a child of the core: windowless, same account, below normal priority, its stdin
///     held by the core. The worker stops when that input ends, so it cannot outlive the core.
/// </summary>
public sealed partial class ProcessWorkerLauncher(EmbeddingConfig config, ILogger<ProcessWorkerLauncher> log)
    : IWorkerLauncher
{
    public bool PipeExists(string pipeName)
    {
        return WorkerPipes.Exists(pipeName);
    }

    public IWorkerProcess Start(string pipeName)
    {
        if (!File.Exists(config.WorkerPath))
            throw new EmbeddingUnavailableException(
                $"the worker executable '{config.WorkerPath}' does not exist (Embedding:WorkerPath)");
        var info = new ProcessStartInfo(config.WorkerPath)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(config.WorkerPath)!
        };
        foreach (var a in config.WorkerArguments(pipeName))
            info.ArgumentList.Add(a);
        Process? process = null;
        try
        {
            // the gate keeps this child from inheriting a concurrent git's pipe ends: the long-lived worker would hold them and
            // that git's output would never end
            ChildStarts.Enter();
            try
            {
                process = Process.Start(info) ??
                          throw new EmbeddingUnavailableException($"the worker '{config.WorkerPath}' did not start");
            }
            finally
            {
                ChildStarts.Gate.Exit();
            }

            var worker = new WorkerProcess(process, log);
            process = null;
            return worker;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException
                                       or UnauthorizedAccessException)
        {
            throw new EmbeddingUnavailableException(
                $"the worker '{config.WorkerPath}' could not be started: {ex.Message}", ex);
        }
        finally
        {
            // started, but not handed over: it is ended here, never left running
            if (process is not null)
                KillQuietly(process, log);
        }
    }

    private static void KillQuietly(Process process, ILogger log)
    {
        try
        {
            process.Kill(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
        {
            LogNoEffect(log, -1, "killing it", ex.Message);
        }

        process.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "embedding worker {Pid}: {What} did nothing: {Why}")]
    static partial void LogNoEffect(ILogger log, int pid, string what, string why);

    private sealed class WorkerProcess : IWorkerProcess
    {
        private const int KeptChars = 500;
        private readonly ILogger _log;
        private readonly Process _process;
        private string? _lastError;

        public WorkerProcess(Process process, ILogger log)
        {
            _process = process;
            _log = log;
            Id = process.Id;
            process.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                    Volatile.Write(ref _lastError, e.Data.Length > KeptChars ? e.Data[..KeptChars] : e.Data);
            };
            process.BeginErrorReadLine();
            try
            {
                process.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                LogNoEffect(log, Id, "lowering its priority", ex.Message); // it has exited already
            }
        }

        public int Id { get; }

        public bool HasExited => _process.HasExited;

        public int? ExitCode => _process.HasExited ? _process.ExitCode : null;

        public string? LastErrorLine => Volatile.Read(ref _lastError);

        public void RequestStop()
        {
            try
            {
                _process.StandardInput.Close();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                LogNoEffect(_log, Id, "closing its input", ex.Message);
            }
        }

        /// <summary>Also waits for the end of its error stream, so <see cref="LastErrorLine" /> is its last line.</summary>
        public async Task<bool> WaitForExitAsync(TimeSpan timeout)
        {
            using var limit = new CancellationTokenSource(timeout);
            try
            {
                await _process.WaitForExitAsync(limit.Token);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        public void Kill()
        {
            try
            {
                _process.Kill(true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
            {
                LogNoEffect(_log, Id, "killing it", ex.Message);
            }
        }

        public void Dispose()
        {
            _process.Dispose();
        }
    }
}

public static partial class WorkerPipes
{
    /// <summary>Read from the pipe directory: opening the pipe to look would take one of the server's connections.</summary>
    public static bool Exists(string name)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            foreach (var path in Directory.EnumerateFiles(@"\\.\pipe\"))
                if (string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false; // the listing failed: the readiness wait goes on until its bound
        }
    }

    /// <summary>The process id of the server at the other end of a connected pipe; null when it cannot be read.</summary>
    public static int? ServerProcessId(NamedPipeClientStream pipe)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        return GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid) ? (int)pid : null;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);
}