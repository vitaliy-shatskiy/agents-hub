using AgentsHub.Ubt.Tests;

[assembly: AssemblyFixture(typeof(UbtTemplateWarm))]

namespace AgentsHub.Ubt.Tests;

/// <summary>Warms this project's template and runs the common commands once, so their EF queries are compiled before the test classes start in parallel.</summary>
public sealed class UbtTemplateWarm() : TemplateWarm(WarmAsync), IAsyncLifetime
{
    private static async Task<IAsyncDisposable> WarmAsync()
    {
        var h = await UbtTestHost.CreateAsync();
        var ct = CancellationToken.None;
        await h.SeedAsync();
        var a = await h.Ubt.CreateTaskAsync(new NewTask("DM", "warm a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "warm b"), ChangeContext.Owner, ct);
        a = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("warm a2"), a.Revision, ChangeContext.Owner,
            ct);
        await h.Ubt.SetStatusAsync(new TaskRef("DM-1"), ItemStatus.InProgress, null, null, ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-1"), "warm note", ChangeContext.Owner, ct);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-2"), "warm", true, ChangeContext.Owner, ct);
        await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), ct);
        await h.Ubt.FindAsync("warm", "DM", 10, ct);
        return h;
    }
}