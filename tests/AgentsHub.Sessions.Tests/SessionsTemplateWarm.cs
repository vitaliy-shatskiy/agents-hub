using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Sessions.Tests;
using static AgentsHub.Sessions.Tests.SessionTestHost;

[assembly: AssemblyFixture(typeof(SessionsTemplateWarm))]

namespace AgentsHub.Sessions.Tests;

/// <summary>Warms this project's templates and runs one capsule start over each, so the first test of a class does not pay the EF query compiles and JIT of that path.</summary>
public sealed class SessionsTemplateWarm() : TemplateWarm(SessionsAsync, MemoryAsync), IAsyncLifetime
{
    private static async Task<IAsyncDisposable> SessionsAsync()
    {
        var h = await CreateAsync();
        await h.SeedAsync();
        await h.TaskAsync("warm");
        await h.DeliverAsync(S1);
        await h.Sessions.EndAsync(S1, Agent(S1), CancellationToken.None);
        return h;
    }

    private static async Task<IAsyncDisposable> MemoryAsync()
    {
        var db = await MemoryCapsuleHub.CreateAsync();
        var ct = CancellationToken.None;
        var ubt = new UbtService(db.Writer, db.Reader, db.Time);
        var memory = new MemoryService(db.Writer, db.Reader, ubt, WorkTermMatcher.None, time: db.Time);
        var sessions = new SessionService(db.Writer, db.Reader, ubt, db.Time, memory);
        var org = await ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, ct);
        var project = await ubt.CreateProjectAsync(org, "DM", "Demo Project", ChangeContext.Owner, ct);
        await ubt.AddRepoAsync("DM", RepoPath, ChangeContext.Owner, ct);
        var fact = await memory.AddFactAsync(new NewFact(org, project.Id, FactType.Feedback, "warm"),
            ChangeContext.Owner, ct);
        await memory.MarkStaleAsync([fact.Id], "warm", ChangeContext.Hub, ct);
        var capsule = await sessions.StartAsync(At(S1), Agent(S1), ct);
        await sessions.AckCapsuleAsync(RepoPath, capsule.LastSeq, Agent(S1), ct);
        await sessions.PeekAsync(At(S1), ct);
        return db;
    }
}