using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using AgentsHub.Contracts.Security;
using Grpc.Core;
using Grpc.Net.Client;

namespace AgentsHub.Hooks;

/// <summary>The gRPC channel to the hub over its named pipe, opened on first use.</summary>
/// <remarks>
///     A pipe <paramref name="security" /> does not verify as the hub's (a process squatting the name while the hub is
///     down) counts as the hub being down: the call fails <c>Unavailable</c> and <paramref name="error" /> gets one line.
/// </remarks>
/// <param name="connected">Called once the pipe is connected and verified, before the first request goes out.</param>
public sealed class HubClient(string pipeName, ITransportSecurity security, TextWriter error, Action? connected = null)
    : IDisposable
{
    public const string IdentityMismatch = "hub identity mismatch";

    public const string DefaultPipeName = "agents-hub";

    /// <summary>Overrides the pipe name; read by the CLI and the hook program (tests point them at a test hub).</summary>
    public const string PipeVariable = "AGHUB_PIPE";

    /// <summary>
    ///     How long a connect waits for a free instance of the pipe; a hub that is down (no pipe) fails at once as
    ///     <c>Unavailable</c>.
    /// </summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(1);

    private GrpcChannel? _channel;
    private int _mismatchReported;

    public void Dispose()
    {
        _channel?.Dispose();
    }

    public static string PipeName(Func<string, string?> env)
    {
        return env(PipeVariable) is { Length: > 0 } name ? name : DefaultPipeName;
    }

    public CallInvoker Invoker()
    {
        return (_channel ??= Open()).CreateCallInvoker();
    }

    private GrpcChannel Open()
    {
        return GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions
        {
            HttpHandler = new SocketsHttpHandler
            {
                ConnectCallback = async (_, ct) =>
                {
                    // the hub may learn who calls, never act as the caller: an elevated session's token must be of no use to the hub account
                    var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous,
                        TokenImpersonationLevel.Identification);
                    try
                    {
                        // ConnectAsync waits out its whole timeout for a pipe that does not exist (a server might create it)
                        if (!NativeMethods.PipeExists(pipeName))
                            throw new IOException($"pipe {pipeName} does not exist: the hub is not running");
                        await pipe.ConnectAsync(ConnectTimeout, ct).ConfigureAwait(false);
                        if (security.VerifyServer(pipe))
                        {
                            connected?.Invoke();
                            return pipe;
                        }

                        if (Interlocked.Exchange(ref _mismatchReported, 1) == 0)
                            // reported once per client, so a cancelled call still writes it
                            await error.WriteLineAsync(IdentityMismatch, CancellationToken.None).ConfigureAwait(false);
                        // nothing was sent to the impostor; an IOException reaches the caller as Unavailable
                        throw new IOException($"pipe {pipeName} is not served by the hub");
                    }
                    catch (TimeoutException ex)
                    {
                        await pipe.DisposeAsync().ConfigureAwait(false);
                        // gRPC reports an IOException in the chain as Unavailable, a bare timeout as Internal
                        throw new IOException(
                            $"pipe {pipeName} accepted no connection within {ConnectTimeout.TotalSeconds:0} s", ex);
                    }
                    catch
                    {
                        await pipe.DisposeAsync().ConfigureAwait(false);
                        throw;
                    }
                }
            }
        });
    }

    private static class NativeMethods
    {
        private const int ErrorFileNotFound = 2;

        /// <summary>
        ///     False only when no instance of the pipe exists at all; a pipe whose instances are all busy exists. Takes no
        ///     instance: <c>WaitNamedPipe</c> returns at once when there is none and waits at most 1 ms for a free one.
        /// </summary>
        public static bool PipeExists(string pipeName)
        {
            return WaitNamedPipe($@"\\.\pipe\{pipeName}", 1) || Marshal.GetLastPInvokeError() != ErrorFileNotFound;
        }

        [DllImport("kernel32.dll", EntryPoint = "WaitNamedPipeW", CharSet = CharSet.Unicode, SetLastError = true,
            ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WaitNamedPipe(string name, uint timeoutMs);
    }
}