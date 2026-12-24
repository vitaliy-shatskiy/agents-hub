using System.Diagnostics;
using Grpc.Core;

namespace AgentsHub.Hooks;

/// <summary>
///     Everything a hook run touches besides its event: output, error, the environment, the hub connection (opened on
///     first use) and the clock. aghub.exe builds one per process; a resident host builds one per event, with the caller's
///     environment. <paramref name="HubBinDir" />: the bin directory of the service the caller was installed beside, where
///     session-start looks for an interrupted swap's journal; null for none.
/// </summary>
public sealed record HookHost(
    TextWriter Out,
    TextWriter Error,
    Func<string, string?> Env,
    Func<CallInvoker> Connect,
    string? HubBinDir = null)
{
    /// <summary>The budget's clock: <see cref="TimeProvider.System" /> unless a test gives its own.</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Runs a child process to its end (the session-start hook's git): <see cref="HookProcess.RunAsync" /> unless a test counts the starts.</summary>
    public Func<ProcessStartInfo, CancellationToken, Task<ProcessRun>> RunProcess { get; init; } = HookProcess.RunAsync;

    /// <summary>The process and machine figures of the run journal's row: this process unless a test gives its own.</summary>
    public IHookRunMeter Meter { get; init; } = SystemHookRunMeter.Instance;

    /// <summary>The run journal's writer (path, line, cap): a file append unless a test gives its own.</summary>
    public Func<string, byte[], CancellationToken, Task> AppendRun { get; init; } = HookRunLog.AppendAsync;
}