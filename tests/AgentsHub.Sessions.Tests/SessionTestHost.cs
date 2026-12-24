using System.Reflection;
using System.Runtime.ExceptionServices;
using AgentsHub.Sessions.Domain;
using AgentsHub.Sessions.Persistence;
using AgentsHub.Ubt.Persistence;

namespace AgentsHub.Sessions.Tests;

public sealed class SessionTestHost : IAsyncDisposable
{
    public const string RepoPath = @"C:\work\sandbox";
    public const string S1 = "1a2b3c4d-0b1c-4d2e-8f30-000000000001";
    public const string S2 = "9c0d1e2f-3a4b-4c5d-8e6f-000000000002";

    private SessionTestHost(TempHubDb db)
    {
        Db = db;
        Ubt = new UbtService(db.Writer, db.Reader, db.Time);
        var proxy = DispatchProxy.Create<IUbtService, PausingUbt>();
        Pause = (PausingUbt)proxy;
        Pause.Inner = Ubt;
        Activity = new SessionActivity(db.Time);
        Sessions = new SessionService(db.Writer, db.Reader, proxy, db.Time, activity: Activity);
    }

    public TempHubDb Db { get; }
    public IUbtService Ubt { get; }
    public ISessionService Sessions { get; }

    public SessionActivity Activity { get; }

    public PausingUbt Pause { get; }

    public ValueTask DisposeAsync()
    {
        return Db.DisposeAsync();
    }

    public static async Task<SessionTestHost> CreateAsync()
    {
        return new SessionTestHost(await TempHubDb.CreateAsync(
            [
                HubContextSpec.For<UbtDbContext>(o => new UbtDbContext(o), true),
                HubContextSpec.For<SessionsDbContext>(o => new SessionsDbContext(o), true)
            ],
            derived: new DerivedSpec(FtsSchema.EnsureAsync, FtsSchema.MissingAsync)));
    }

    public async Task SeedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var org = await Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, ct);
        await Ubt.CreateProjectAsync(org, "DM", "Demo Project", ChangeContext.Owner, ct);
        await Ubt.AddRepoAsync("DM", RepoPath, ChangeContext.Owner, ct);
    }

    public Task<TaskView> TaskAsync(string title)
    {
        return Ubt.CreateTaskAsync(new NewTask("DM", title), ChangeContext.Owner,
            TestContext.Current.CancellationToken);
    }

    public static ChangeContext Agent(string session)
    {
        return new ChangeContext(session, "default", "model-x", "claude-code", null);
    }

    public static CapsuleRequest At(string? session, string cwd = RepoPath)
    {
        return new CapsuleRequest(session, cwd, []);
    }

    public Task<CapsuleResult> StartAsync(string session, string cwd = RepoPath)
    {
        return Sessions.StartAsync(At(session, cwd), Agent(session), TestContext.Current.CancellationToken);
    }

    public Task AckAsync(string session, long lastSeq, string cwd = RepoPath)
    {
        return Sessions.AckCapsuleAsync(cwd, lastSeq, Agent(session), TestContext.Current.CancellationToken);
    }

    public async Task<CapsuleResult> DeliverAsync(string session)
    {
        var capsule = await StartAsync(session);
        await AckAsync(session, capsule.LastSeq);
        return capsule;
    }

    public Task<long> MarkAsync()
    {
        return Db.ScalarAsync("SELECT LastSeenSeq FROM sess_CapsuleMark");
    }

    public Task AddPlaceholderAsync(string placeholder, long taskId, string? session)
    {
        return Db.Writer.WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var db = s.Db<SessionsDbContext>();
            db.Placeholders.Add(new PlaceholderMap
            { Placeholder = placeholder, TaskId = taskId, SessionKey = session, CreatedAt = s.Now });
            await db.SaveChangesAsync(c);
            return 0;
        }, TestContext.Current.CancellationToken);
    }

    public static List<string> Rows(string text, string section)
    {
        return
        [
            .. text.Split('\n').SkipWhile(l => !l.StartsWith(section + "[", StringComparison.Ordinal)).Skip(1)
                .TakeWhile(l => l.StartsWith("  ", StringComparison.Ordinal)).Select(l => l[2..])
        ];
    }
}

/// <summary>
///     Forwards to <see cref="Inner" />; when <see cref="Armed" />, the next <c>ReadyAsync</c> signals
///     <see cref="Entered" /> and waits for
///     <see cref="Release" />, holding its caller between its earlier reads and its write.
/// </summary>
public class PausingUbt : DispatchProxy
{
    public IUbtService Inner { get; set; } = null!;
    public bool Armed { get; set; }
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name == nameof(IUbtService.ReadyAsync) && Armed)
        {
            Armed = false;
            return PausedReadyAsync((string)args![0]!, (int)args[1]!, (CancellationToken)args[2]!);
        }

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

    private async Task<IReadOnlyList<TaskView>> PausedReadyAsync(string projectKey, int limit, CancellationToken ct)
    {
        Entered.SetResult();
        await Release.Task.WaitAsync(ct);
        return await Inner.ReadyAsync(projectKey, limit, ct);
    }
}