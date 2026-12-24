using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using AgentsHub.Contracts.Security;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AgentsHub.Cli.Tests;

/// <summary>A <see cref="FakeHub" /> served as gRPC over HTTP/2 on a named pipe owned by this user, so a hook process reaches it through its real pipe client and identity check.</summary>
[SupportedOSPlatform("windows")]
public sealed class PipeHub : IAsyncDisposable
{
    private readonly WebApplication _app;

    private PipeHub(WebApplication app, string pipeName)
    {
        _app = app;
        PipeName = pipeName;
    }

    public string PipeName { get; }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();
    }

    public static async Task<PipeHub> StartAsync(FakeHub hub, CancellationToken ct)
    {
        var pipeName = "aghub-hookexe-test-" + Guid.NewGuid().ToString("N");
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseNamedPipes(o =>
        {
            // the owner is set explicitly, as the hub does, so an elevated test run does not make the Administrators group the owner
            o.CurrentUserOnly = false;
            o.PipeSecurity = new WindowsTransportSecurity(pipeName: pipeName).CreatePipeSecurity();
        });
        builder.WebHost.ConfigureKestrel(k => k.ListenNamedPipe(pipeName, l => l.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(hub);
        var app = builder.Build();
        app.MapGrpcService<HubService>();
        app.MapGrpcService<MemoryService>();
        await app.StartAsync(ct);
        return new PipeHub(app, pipeName);
    }

    private static Task<TResponse> AnswerAsync<TRequest, TResponse>(FakeHub hub, string rpc, TRequest request,
        ServerCallContext context)
        where TRequest : class, IMessage where TResponse : class, IMessage
    {
        var method =
            new Method<TRequest, TResponse>(MethodType.Unary, "fake", rpc, Unused<TRequest>(), Unused<TResponse>());
        lock (hub.Calls)
        {
            return hub.AsyncUnaryCall(method, null, new CallOptions(cancellationToken: context.CancellationToken),
                request).ResponseAsync;
        }
    }

    // the FakeHub reads only the method's name
    private static Marshaller<T> Unused<T>()
    {
        return Marshallers.Create<T>(_ => [], _ => throw new NotSupportedException("never marshalled"));
    }

    [SuppressMessage("Performance", "CA1812", Justification = "MapGrpcService creates it")]
    private sealed class HubService(FakeHub hub) : Hub.HubBase
    {
        public override Task<CapsuleReply> SessionStart(SessionStartRequest request, ServerCallContext context)
        {
            return AnswerAsync<SessionStartRequest, CapsuleReply>(hub, nameof(SessionStart), request, context);
        }

        public override Task<AckCapsuleReply> AckCapsule(AckCapsuleRequest request, ServerCallContext context)
        {
            return AnswerAsync<AckCapsuleRequest, AckCapsuleReply>(hub, nameof(AckCapsule), request, context);
        }

        public override Task<HeartbeatReply> Heartbeat(HeartbeatRequest request, ServerCallContext context)
        {
            return AnswerAsync<HeartbeatRequest, HeartbeatReply>(hub, nameof(Heartbeat), request, context);
        }

        public override Task<SessionEndReply> SessionEnd(SessionEndRequest request, ServerCallContext context)
        {
            return AnswerAsync<SessionEndRequest, SessionEndReply>(hub, nameof(SessionEnd), request, context);
        }
    }

    [SuppressMessage("Performance", "CA1812", Justification = "MapGrpcService creates it")]
    private sealed class MemoryService(FakeHub hub) : HubMemory.HubMemoryBase
    {
        public override Task<FileChangedReply> FileChanged(FileChangedRequest request, ServerCallContext context)
        {
            return AnswerAsync<FileChangedRequest, FileChangedReply>(hub, nameof(FileChanged), request, context);
        }

        public override Task<PushReply> Push(PushRequest request, ServerCallContext context)
        {
            return AnswerAsync<PushRequest, PushReply>(hub, nameof(Push), request, context);
        }

        public override Task<PushAckReply> PushAck(PushAckRequest request, ServerCallContext context)
        {
            return AnswerAsync<PushAckRequest, PushAckReply>(hub, nameof(PushAck), request, context);
        }

        public override Task<PackReply> Pack(PackRequest request, ServerCallContext context)
        {
            return AnswerAsync<PackRequest, PackReply>(hub, nameof(Pack), request, context);
        }
    }
}