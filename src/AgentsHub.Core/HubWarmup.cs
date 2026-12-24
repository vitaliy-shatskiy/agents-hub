using System.IO.Pipes;
using System.Security.Principal;
using AgentsHub.Sessions;
using Grpc.Core;
using Grpc.Net.Client;
using Wire = AgentsHub.Contracts;

namespace AgentsHub.Core;

public sealed record HubPipe(string Name);

/// <summary>
///     Runs the session start path once at hub start so the first hook does not pay for first use. The store part runs
///     before the pipe opens, at most <see cref="StartCap" />; then one <c>Capsule</c> call over the pipe. Nothing is
///     changed and a failure is only logged.
/// </summary>
internal sealed partial class HubWarmup(ISessionService sessions, HubPipe pipe, TimeProvider time, ILogger<HubWarmup> log)
    : IHostedLifecycleService, IDisposable
{
    /// <summary>The longest the call to the hub's own pipe may take.</summary>
    private static readonly TimeSpan CallDeadline = TimeSpan.FromSeconds(10);

    /// <summary>The longest the start waits for the warm-up of the store before the pipe opens.</summary>
    internal static readonly TimeSpan DefaultStartCap = TimeSpan.FromSeconds(2);

    private readonly CancellationTokenSource _stopping = new();
    private Task _ownPipe = Task.CompletedTask;
    private Task _store = Task.CompletedTask;

    internal TimeSpan StartCap { get; init; } = DefaultStartCap;

    public void Dispose()
    {
        _stopping.Dispose();
    }

    /// <summary>Registered after <see cref="HubMigration" />. On its own thread: the first use of the store's model does not yield.</summary>
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        _store = Task.Run(() => RunAsync(sessions.WarmUpAsync, _stopping.Token), CancellationToken.None);
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (await Task.WhenAny(_store, Task.Delay(StartCap, time, waiting.Token)).ConfigureAwait(false) == _store)
            await waiting.CancelAsync().ConfigureAwait(false);
        else if (!cancellationToken.IsCancellationRequested)
            LogSlow(log, StartCap.TotalSeconds);
    }

    /// <summary>The server is listening by now: hosted services start before this phase.</summary>
    public Task StartedAsync(CancellationToken cancellationToken)
    {
        var store = _store;
        _ownPipe = Task.Run(async () =>
        {
            await store.ConfigureAwait(false);
            await RunAsync(CallOwnPipeAsync, _stopping.Token).ConfigureAwait(false);
        }, CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>Waits for both runs before the stores are disposed; the host's stop deadline ends the wait.</summary>
    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        var runs = Task.WhenAll(_store, _ownPipe);
        await Task.WhenAny(runs, Task.Delay(Timeout.Infinite, cancellationToken)).ConfigureAwait(false);
        if (!runs.IsCompleted)
            LogLeftRunning(log);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StoppedAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <summary>Runs one part of the warm-up; never throws.</summary>
    private async Task RunAsync(Func<CancellationToken, Task> part, CancellationToken ct)
    {
        try
        {
            await part(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ct.IsCancellationRequested && ex is OperationCanceledException or RpcException)
        {
            // the hub is stopping
        }
        catch (Exception ex)
        {
            LogFailed(log, ex);
        }
    }

    /// <summary>One read-only call to the hub's own pipe: the capsule of a directory in no project.</summary>
    private async Task CallOwnPipeAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions
        {
            HttpHandler = new SocketsHttpHandler
            {
                ConnectCallback = async (_, c) =>
                {
                    // identification level only, as every client connects
                    var stream = new NamedPipeClientStream(".", pipe.Name, PipeDirection.InOut,
                        PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
                    try
                    {
                        await stream.ConnectAsync(c).ConfigureAwait(false);
                        return stream;
                    }
                    catch
                    {
                        await stream.DisposeAsync().ConfigureAwait(false);
                        throw;
                    }
                }
            }
        });
        var request = new Wire.PeekCapsuleRequest
        {
            Envelope = new Wire.Envelope
            { Agent = "hub", Session = "warm-up", Cwd = Path.Combine(AppContext.BaseDirectory, "warm-up") }
        };
        await new Wire.Hub.HubClient(channel)
            .CapsuleAsync(request, deadline: TimeProvider.System.GetUtcNow().UtcDateTime + CallDeadline, cancellationToken: ct).ResponseAsync
            .ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "warm-up of the session start path failed; the first session start will be slower")]
    static partial void LogFailed(ILogger log, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning,
        Message =
            "warm-up of the session start path took over {Seconds} s; the pipe opens without waiting for it and the first session start may be slower")]
    static partial void LogSlow(ILogger log, double seconds);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "warm-up of the session start path still ran at the stop deadline; the stop goes on without it")]
    static partial void LogLeftRunning(ILogger log);
}