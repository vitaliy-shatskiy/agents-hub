using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using AgentsHub.Install.Machine;
using Microsoft.Win32.SafeHandles;
using static AgentsHub.Install.Windows.NativeFiles;

namespace AgentsHub.Install.Windows;

/// <summary>
///     The one adapter that starts a process. A child runs windowless with output captured, the removed prefixes stripped
///     case-insensitively, its tree killed at the timeout. Another process is told from a reused id by its start time.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsProcesses(TimeProvider time) : IProcesses
{
    public CurrentProcess Current()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new CurrentProcess(Environment.ProcessId,
            Environment.ProcessPath ?? throw new InvalidOperationException("this process has no image path"),
            identity.User?.Value ?? throw new InvalidOperationException("this process has no user SID"));
    }

    public ProcessFacts? Find(int id)
    {
        using var process = OpenProcess(ProcessQueryLimitedInformation, false, id);
        return process.IsInvalid ? null : Facts(id, process);
    }

    public IReadOnlyList<ProcessFacts> Running()
    {
        var ids = Process.GetProcesses().Select(p =>
        {
            using (p)
                return p.Id;
        }).ToList();
        return [.. ids.Select(Find).OfType<ProcessFacts>()];
    }

    public async Task<bool> WaitForExitAsync(int id, DateTimeOffset startedUtc, TimeSpan timeout, CancellationToken ct)
    {
        using var process = OpenProcess(ProcessQueryLimitedInformation | (uint)AccessMask.Synchronize, false, id);
        if (process.IsInvalid || Facts(id, process).StartedUtc != startedUtc)
            return true; // gone already, or the id now names another process
        using var exited = new ProcessExit(process);
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = ThreadPool.RegisterWaitForSingleObject(exited, (_, _) => done.TrySetResult(true), null,
            Timeout.Infinite, true);
        try
        {
            using var stopDelay = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var first = await Task.WhenAny(done.Task, Task.Delay(timeout, time, stopDelay.Token)).ConfigureAwait(false);
            await stopDelay.CancelAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return first == done.Task;
        }
        finally
        {
            _ = registration.Unregister(null);
        }
    }

    public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Path.IsPathFullyQualified(request.FileName))
            throw new ArgumentException($"{request.FileName} is no full path: a child is never found by PATH",
                nameof(request));
        using var child = Process.Start(StartInfo(request))
                          ?? throw new InvalidOperationException($"{request.FileName} did not start");
        var output = child.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var error = child.StandardError.ReadToEndAsync(CancellationToken.None);
        using var limit = request.Timeout is { } timeout
            ? new CancellationTokenSource(timeout, time)
            : new CancellationTokenSource();
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        var timedOut = false;
        try
        {
            await child.WaitForExitAsync(both.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            KillTree(child);
            // the kill must finish whatever cancelled the wait: no child is left running
            await child.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            timedOut = true;
        }

        return new ProcessResult(child.ExitCode, await output.ConfigureAwait(false),
            await error.ConfigureAwait(false), timedOut);
    }

    private static ProcessStartInfo StartInfo(ProcessRequest request)
    {
        var info = new ProcessStartInfo(request.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (request.WorkingDirectory is { } directory)
            info.WorkingDirectory = directory;
        foreach (var argument in request.Arguments)
            info.ArgumentList.Add(argument);
        foreach (var name in info.Environment.Keys.Where(n =>
                     request.RemovedPrefixes.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToList())
            _ = info.Environment.Remove(name);
        foreach (var (name, value) in request.Environment)
        {
            if (value is null)
                _ = info.Environment.Remove(name);
            else
                info.Environment[name] = value;
        }

        return info;
    }

    private static void KillTree(Process child)
    {
        try
        {
            child.Kill(true);
        }
        catch (InvalidOperationException ex)
        {
            Trace.TraceInformation($"the child exited before the kill: {ex.Message}");
        }
    }

    private static ProcessFacts Facts(int id, SafeWaitHandle process)
    {
        var started = GetProcessTimes(process, out var creation, out _, out _, out _)
            ? DateTimeOffset.FromFileTime(creation).ToUniversalTime()
            : throw new Win32Exception(Marshal.GetLastPInvokeError(), $"GetProcessTimes {id}");
        var name = new char[32 * 1024];
        var size = name.Length;
        var image = QueryFullProcessImageName(process, 0, name, ref size) ? new string(name, 0, size) : null;
        return new ProcessFacts(id, started, image);
    }

    /// <summary>Disposing both closes the one handle once.</summary>
    private sealed class ProcessExit : WaitHandle
    {
        public ProcessExit(SafeWaitHandle process)
        {
            SafeWaitHandle = process;
        }
    }
}
