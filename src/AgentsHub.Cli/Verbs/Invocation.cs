using System.CommandLine;
using System.Globalization;
using System.Text.Encodings.Web;
using AgentsHub.Atlas.Probe;
using AgentsHub.Cli.Queue;
using AgentsHub.Contracts;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Core.Interceptors;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     One verb's run: its parse result, the caller envelope, the hub client (connected on first use) and the
///     writers.
/// </summary>
public sealed class Invocation(CliHost host, ParseResult parse, GlobalOptions globals, CancellationToken ct)
{
    public static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     Replaces <see cref="Deadline" /> with its whole seconds: end-to-end tests raise it so a busy machine does not fail
    ///     a call.
    /// </summary>
    public const string DeadlineVariable = "AGHUB_CALL_DEADLINE_SECONDS";

    /// <summary>A larger value is cut to this, so no value lifts the deadline.</summary>
    public static readonly TimeSpan DeadlineCeiling = TimeSpan.FromSeconds(60);

    private Hub.HubClient? _hub;

    private CallInvoker? _invoker;
    private HubMemory.HubMemoryClient? _memory;
    private HubGit.HubGitClient? _git;

    public TextWriter Out => host.Out;
    public TextWriter Error => host.Error;

    private CallInvoker Invoker => _invoker ??= host.Connect().Intercept(new CallRecorder(this));

    public Hub.HubClient Hub => _hub ??= new Hub.HubClient(Invoker);

    public HubMemory.HubMemoryClient Memory => _memory ??= new HubMemory.HubMemoryClient(Invoker);

    public HubGit.HubGitClient Git => _git ??= new HubGit.HubGitClient(Invoker);

    /// <summary>The last rpc sent and its request; the write an unreachable hub leaves to the queue.</summary>
    public (string Rpc, IMessage Request)? Sent { get; private set; }

    public IList<(string Rpc, IMessage Request, IMessage Reply)> Succeeded { get; } = [];

    public bool Json => parse.GetValue(globals.Json);

    public bool WriteFlag => parse.GetValue(globals.Write);

    public Func<string, string?> Env => host.Env;

    /// <summary>The machine the deployment probe reads (a test names a fake); null = this PC, where there is a probe for it.</summary>
    public Func<IDeployMachine?>? DeployMachine => host.DeployMachine;

    /// <summary>The offline queue; null when the environment names no place for it.</summary>
    public LocalQueue? Queue { get; } = LocalQueue.For(host.Env);

    public ProjectCache? Projects { get; } = ProjectCache.For(host.Env);

    /// <summary>
    ///     This run's call deadline: <see cref="Deadline" />, or the whole positive seconds <see cref="DeadlineVariable" />
    ///     names, at most <see cref="DeadlineCeiling" />.
    /// </summary>
    public TimeSpan CallDeadline =>
        int.TryParse(host.Env(DeadlineVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) &&
        seconds > 0
            ? TimeSpan.FromSeconds(Math.Min(seconds, DeadlineCeiling.TotalSeconds))
            : Deadline;

    public CallOptions Call => CallWithin(CallDeadline);

    public string Cwd => parse.GetValue(globals.Cwd) is { Length: > 0 } cwd
        ? Path.GetFullPath(cwd, host.CurrentDirectory)
        : host.CurrentDirectory;

    /// <summary>The flags a follow-up command needs to address the same project: <c>--cwd</c> when given.</summary>
    public string Scope => Given(globals.Cwd) ? $" --cwd {Quote(Cwd)}" : "";

    /// <summary>A call that may take longer than <see cref="Deadline" /> (a bulk import).</summary>
    public CallOptions CallWithin(TimeSpan deadline)
    {
        return new CallOptions(deadline: TimeProvider.System.GetUtcNow().UtcDateTime.Add(deadline), cancellationToken: ct);
    }

    public string FullPath(string path)
    {
        return Path.GetFullPath(path, host.CurrentDirectory);
    }

    public T? Value<T>(Option<T> option)
    {
        return parse.GetValue(option);
    }

    public T? Value<T>(Argument<T> argument)
    {
        return parse.GetValue(argument);
    }

    /// <summary>True when the option stands on the command line (a default value does not count).</summary>
    public bool Given(Option option)
    {
        return parse.GetResult(option) is { Implicit: false };
    }

    public Envelope ReadEnvelope()
    {
        return CallerEnvelope.FromEnvironment(host.Env, Cwd);
    }

    /// <summary>The envelope of a write: a fresh version-7 idempotency key per CLI command.</summary>
    public Envelope WriteEnvelope()
    {
        var e = ReadEnvelope();
        e.IdempotencyKey = Guid.CreateVersion7().ToString();
        return e;
    }

    /// <summary>
    ///     The text of <paramref name="text" /> or the content of <paramref name="file" /> (trailing line ends removed),
    ///     at most one of them.
    /// </summary>
    /// <exception cref="UsageException">
    ///     Both are given, the file cannot be read, or neither is given while
    ///     <paramref name="required" />.
    /// </exception>
    public string? TextOrFile(Option<string> text, Option<string> file, bool required)
    {
        var inline = Value(text);
        var path = Value(file);
        if (inline is not null && path is not null)
            throw new UsageException($"give {text.Name} or {file.Name}, not both");
        if (path is not null)
            try
            {
                return File.ReadAllText(Path.GetFullPath(path, host.CurrentDirectory)).TrimEnd('\r', '\n');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new UsageException($"cannot read {file.Name} {path}: {ex.Message}");
            }

        if (inline is null && required)
            throw new UsageException($"{text.Name} or {file.Name} is required");
        return inline;
    }

    /// <summary>
    ///     A two-step form (D45, D76): any <paramref name="aliasFlags" />, <c>--write</c>, <c>--stage</c> or <c>--docs</c> on
    ///     the command line.
    /// </summary>
    public bool AliasMode(params Option[] aliasFlags)
    {
        return aliasFlags.Any(Given) || Given(globals.Write) || Given(globals.Stage) || Given(globals.Docs);
    }

    /// <summary>
    ///     The dry-run gate: in <paramref name="aliasMode" /> (a two-step form, or a verb that is always gated)
    ///     without <c>--write</c> runs <see cref="DryRunAsync" />, otherwise <paramref name="send" />.
    /// </summary>
    public async Task<int> WriteAsync(bool aliasMode, string rpc, IMessage request, Func<Task<int>> send)
    {
        return aliasMode && !parse.GetValue(globals.Write)
            ? await DryRunAsync(rpc, request, "add --write").ConfigureAwait(false)
            : await send().ConfigureAwait(false);
    }

    /// <summary>
    ///     Prints the request instead of sending it, first line <c>DRY RUN</c> (the exit code stays 0, so readers check that
    ///     line) or <c>"dryRun":true</c> with <c>--json</c>; the hub is not contacted. <paramref name="apply" />: how to apply.
    /// </summary>
    public async Task<int> DryRunAsync(string rpc, IMessage request, string apply)
    {
        var body = JsonFormatter.Default.Format(request);
        await Out.WriteLineAsync(Json
            ? $"{{\"dryRun\":true,\"call\":\"{JavaScriptEncoder.Default.Encode(rpc)}\",\"request\":{body}}}"
            : $"DRY RUN, nothing written: {rpc} {body} - {apply}").ConfigureAwait(false);
        return Exit.Ok;
    }

    public async Task<int> PrintAsync(IMessage reply, Func<string> toon)
    {
        await Out.WriteAsync(Json ? JsonFormatter.Default.Format(reply) + "\n" : toon()).ConfigureAwait(false);
        return Exit.Ok;
    }

    public static string Quote(string s)
    {
        return s.Length > 0 && !s.Any(c => char.IsWhiteSpace(c) || c is '"' or '\'')
            ? s
            : "\"" + s.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    public static string Number(long n)
    {
        return n.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Records each unary call into <see cref="Sent" /> and, once answered, <see cref="Succeeded" />.</summary>
    private sealed class CallRecorder(Invocation run) : Interceptor
    {
        public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(TRequest request,
            ClientInterceptorContext<TRequest, TResponse> context,
            AsyncUnaryCallContinuation<TRequest, TResponse> continuation)
        {
            var rpc = context.Method.Name;
            run.Sent = (rpc, (IMessage)request);
            var call = continuation(request, context);
            return new AsyncUnaryCall<TResponse>(RecordAsync(call), call.ResponseHeadersAsync,
                call.GetStatus, call.GetTrailers, call.Dispose);

            async Task<TResponse> RecordAsync(AsyncUnaryCall<TResponse> sent)
            {
                var reply = await sent.ConfigureAwait(false);
                run.Succeeded.Add((rpc, (IMessage)request, (IMessage)reply));
                return reply;
            }
        }
    }
}