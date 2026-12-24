using System.Reflection;
using System.Runtime.ExceptionServices;
using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Sessions;
using AgentsHub.Sessions.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A committed note or link reports success: no read after it may turn it into a failure a retry duplicates.</summary>
public sealed class WriteReplyTests
{
    [Fact]
    public async Task Note_ReadsFailingAfterTheWrite_StillReportsTheCommittedNote()
    {
        await using var h = await Host.CreateAsync();
        var reply = await h.Hub.Note(new NoteRequest { Envelope = Host.Owner, Ref = "1", Text = "n" },
            Host.Call("Note"));
        Assert.Equal("DM-1", reply.DisplayId);
        Assert.True(h.Ubt.Written);
    }

    [Fact]
    public async Task Link_ReadsFailingAfterTheWrite_StillReportsTheCommittedLink()
    {
        await using var h = await Host.CreateAsync();
        var reply = await h.Hub.Link(
            new LinkRequest { Envelope = Host.Owner, From = "1", Type = "blocks", To = "DM-2" }, Host.Call("Link"));
        Assert.Equal(("DM-1", "DM-2"), (reply.From, reply.To));
        Assert.True(h.Ubt.Written);
    }

    private sealed class Host : IAsyncDisposable
    {
        private const string RepoPath = @"C:\work\sandbox";

        private Host(TempHubDb db, ReadFailsAfterWrite ubt, HubGrpcService hub)
        {
            Db = db;
            Ubt = ubt;
            Hub = hub;
        }

        public static Envelope Owner => new() { Agent = "owner", Cwd = RepoPath };

        public TempHubDb Db { get; }
        public ReadFailsAfterWrite Ubt { get; }
        public HubGrpcService Hub { get; }

        public ValueTask DisposeAsync()
        {
            return Db.DisposeAsync();
        }

        public static ReplayCallContext Call(string method)
        {
            return new ReplayCallContext(method, TestContext.Current.CancellationToken);
        }

        public static async Task<Host> CreateAsync()
        {
            var ct = TestContext.Current.CancellationToken;
            var db = await TempHubDb.CreateAsync(
                [
                    HubContextSpec.For<UbtDbContext>(o => new UbtDbContext(o), true),
                    HubContextSpec.For<SessionsDbContext>(o => new SessionsDbContext(o), true)
                ],
                derived: new DerivedSpec(FtsSchema.EnsureAsync, FtsSchema.MissingAsync));
            var inner = new UbtService(db.Writer, db.Reader, db.Time);
            var org = await inner.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, ct);
            await inner.CreateProjectAsync(org, "DM", "Demo", ChangeContext.Owner, ct);
            await inner.AddRepoAsync("DM", RepoPath, ChangeContext.Owner, ct);
            await inner.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
            await inner.CreateTaskAsync(new NewTask("DM", "b"), ChangeContext.Owner, ct);
            var proxy = DispatchProxy.Create<IUbtService, ReadFailsAfterWrite>();
            var ubt = (ReadFailsAfterWrite)proxy;
            ubt.Inner = inner;
            var sessions = new SessionService(db.Writer, db.Reader, proxy, db.Time);
            var replayer = new QueueReplayer(new QueueOptions(null), proxy, sessions, db.Reader, db.Time,
                NullLogger<QueueReplayer>.Instance);
            return new Host(db, ubt, new HubGrpcService(proxy, sessions, replayer));
        }
    }
}

/// <summary>Once a note or link is written, every task read fails as a missed deadline does.</summary>
public class ReadFailsAfterWrite : DispatchProxy
{
    public IUbtService Inner { get; set; } = null!;
    public bool Written { get; private set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name == nameof(IUbtService.GetTaskAsync) && Written)
            return Task.FromException<TaskView>(
                new OperationCanceledException("the read after the write missed its deadline"));
        if (targetMethod.Name is nameof(IUbtService.AddNoteAsync) or nameof(IUbtService.AddLinkAsync))
            Written = true;
        try
        {
            return targetMethod.Invoke(Inner, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(ex.InnerException);
            throw;
        }
    }
}
