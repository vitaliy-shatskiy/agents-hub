using System.Collections.Concurrent;
using AgentsHub.Atlas.Probe;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.Time.Testing;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

public sealed class FakeHub : CallInvoker
{
    public const string Repo = @"C:\work\sandbox";

    /// <summary>
    ///     Completes once a delayed call's wait is on <see cref="Time" />: moving a fake clock earlier would not reach
    ///     it.
    /// </summary>
    private readonly TaskCompletionSource _delayArmed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IList<(string Rpc, IMessage Request)> Calls { get; } = [];

    public IDictionary<string, DateTime?> Deadlines { get; } = new Dictionary<string, DateTime?>(StringComparer.Ordinal);

    public string CurrentDirectory { get; init; } = Repo;

    public IDictionary<string, Func<IMessage, IMessage>> Replies { get; } = new Dictionary<string, Func<IMessage, IMessage>>(StringComparer.Ordinal)
    {
        ["Add"] = _ => new AddReply { Task = Info("DM-1") },
        ["Update"] = _ => new UpdateReply { Task = Info("DM-1", revision: 2) },
        ["Claim"] = _ => new ClaimReply { Task = Info("DM-1") },
        ["Release"] = _ => new ReleaseReply { Task = Info("DM-1") },
        ["Note"] = _ => new NoteReply { NoteId = 1, DisplayId = "DM-1" },
        ["Link"] = _ => new LinkReply { LinkId = 1, From = "DM-1", To = "DM-2" },
        ["ProjectAdd"] = _ => new ProjectAddReply { Project = new ProjectInfo { Key = "AG", Name = "Agents Hub" } }
    };

    /// <summary>The machine the deployment probe reads in <c>atlas push</c>: empty unless a test names one, never the real one.</summary>
    public IDeployMachine Machine { get; init; } = new BareMachine();

    public ConcurrentDictionary<string, string?> Env { get; } = new(StringComparer.Ordinal)
    {
        ["CLAUDE_CODE_SESSION_ID"] = "s1",
        ["CLAUDE_CONFIG_DIR"] = null,
        ["AI_AGENT"] = null
    };

    public IDictionary<string, TimeSpan> Delays { get; } = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);

    /// <summary>
    ///     The delayed rpcs whose delay ran out with the caller still waiting (<see cref="Delays" />); a call its caller
    ///     cut is only in <see cref="Calls" />.
    /// </summary>
    public ConcurrentQueue<string> Answered { get; } = new();

    /// <summary>
    ///     The clock <see cref="Delays" /> run on: a test that gives the hook host a fake clock gives it here too and
    ///     advances it.
    /// </summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;

    public ISet<string> Stalls { get; } = new HashSet<string>(StringComparer.Ordinal);

    public static TaskInfo Info(string displayId, string status = "open", long revision = 1, string title = "t")
    {
        return new TaskInfo
        {
            DisplayId = displayId, Status = status, DisplayStatus = status, Priority = "P2", Title = title,
            Type = "Task", Revision = revision
        };
    }

    public T One<T>(string rpc) where T : IMessage
    {
        var call = Assert.Single(Calls);
        Assert.Equal(rpc, call.Rpc);
        return Assert.IsType<T>(call.Request);
    }

    public async Task<(int Exit, string Out, string Error)> RunAsync(params string[] args)
    {
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var host = new CliHost(output, error, name => Env.GetValueOrDefault(name), CurrentDirectory, () => this,
            () => Machine);
        var exit = await Aghub.RunAsync(args, host, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }

    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method,
        string? host,
        CallOptions options, TRequest request)
    {
        Calls.Add((method.Name, (IMessage)request));
        Deadlines[method.Name] = options.Deadline;
        if (Stalls.Contains(method.Name))
            return new AsyncUnaryCall<TResponse>(StallAsync<TResponse>(options.CancellationToken),
                Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });
        TResponse? value = default;
        RpcException? fault = null;
        try
        {
            value = Replies.TryGetValue(method.Name, out var answer)
                ? (TResponse)answer((IMessage)request)
                : Activator.CreateInstance<TResponse>();
        }
        catch (RpcException ex)
        {
            fault = ex;
        }

        Task<TResponse> reply;
        if (Delays.TryGetValue(method.Name, out var delay))
            reply = LateAsync(method.Name, value, fault, delay, options.CancellationToken);
        else
            reply = fault is null ? Task.FromResult(value!) : Task.FromException<TResponse>(fault);
        return new AsyncUnaryCall<TResponse>(reply, Task.FromResult(new Metadata()), () => Status.DefaultSuccess,
            () => [], () => { });
    }

    public void Answer(string rpc, Func<IMessage, IMessage> reply)
    {
        Replies[rpc] = reply;
    }

    private async Task<TResponse> LateAsync<TResponse>(string rpc, TResponse? value, RpcException? fault,
        TimeSpan delay, CancellationToken ct)
    {
        var wait = Task.Delay(delay, Time, ct);
        _delayArmed.TrySetResult();
        await wait;
        Answered.Enqueue(rpc);
        return fault is null ? value! : throw fault;
    }

    public async Task AdvanceAfterDelayedCallAsync(FakeTimeProvider clock, TimeSpan by)
    {
        ArgumentNullException.ThrowIfNull(clock);
        await _delayArmed.Task.WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
        clock.Advance(by);
    }

    private static async Task<TResponse> StallAsync<TResponse>(CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        throw new InvalidOperationException("unreachable");
    }

    public override TResponse BlockingUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host,
        CallOptions options,
        TRequest request)
    {
        throw new NotSupportedException();
    }

    public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method,
        string? host, CallOptions options, TRequest request)
    {
        throw new NotSupportedException();
    }

    public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method,
        string? host, CallOptions options)
    {
        throw new NotSupportedException();
    }

    public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method, string? host, CallOptions options)
    {
        throw new NotSupportedException();
    }

    private sealed class BareMachine : IDeployMachine
    {
        public string Name => "TESTPC";

        public string Expand(string path)
        {
            return path;
        }

        public Task<ProbedService?> ServiceAsync(string name, CancellationToken ct)
        {
            return Task.FromResult<ProbedService?>(null);
        }

        public Task<string?> FailureAsync(string name, CancellationToken ct)
        {
            return Task.FromResult<string?>(null);
        }

        public ProbedPath? Path(string path)
        {
            return null;
        }

        public bool? Pipe(string name)
        {
            return null;
        }

        public ProbedAccount? Account(string name)
        {
            return null;
        }

        public IReadOnlyList<string>? Versions(string directory)
        {
            return null;
        }
    }
}