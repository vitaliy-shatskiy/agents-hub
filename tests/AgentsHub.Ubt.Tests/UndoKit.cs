namespace AgentsHub.Ubt.Tests;

internal static class UndoKit
{
    public static readonly ChangeContext Site = new("site:abcd", null, null, "owner", null);
    public static readonly ChangeContext Agent = new("s1", null, null, "a1", null);

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<UbtTestHost> HostAsync()
    {
        var h = await UbtTestHost.CreateAsync();
        await h.SeedAsync();
        return h;
    }

    public static Task<TaskView> TaskAsync(UbtTestHost h, string title, Priority priority = Priority.P2)
    {
        return h.Ubt.CreateTaskAsync(
            new NewTask("DM", title, Priority: priority, Acceptance: priority <= Priority.P1 ? "AC1" : null), Agent,
            Ct);
    }

    public static Task<TaskView> GetAsync(UbtTestHost h, string id)
    {
        return h.Ubt.GetTaskAsync(new TaskRef(id), Ct);
    }

    public static Task<UndoPreview> PreviewAsync(UbtTestHost h, int steps = 1, UndoDirection dir = UndoDirection.Undo)
    {
        return h.Ubt.UndoPreviewAsync(dir, steps, Ct);
    }

    public static async Task<UndoResult> ApplyAsync(UbtTestHost h, int steps = 1,
        UndoDirection dir = UndoDirection.Undo, params UndoFieldRef[] confirm)
    {
        var p = await PreviewAsync(h, steps, dir);
        return await h.Ubt.ApplyUndoAsync(dir, Inputs(p, confirm), Site, Ct);
    }

    public static IReadOnlyList<UndoStepInput> Inputs(UndoPreview p, params UndoFieldRef[] confirm)
    {
        return
        [
            .. p.Steps.Select(s => new UndoStepInput(s.WriteId,
                [.. s.Tasks.Select(t => new TaskAt(new TaskRef(t.DisplayId), t.Revision))], confirm))
        ];
    }

    public static UndoChange Line(UndoPreview p, string field, int step = 0)
    {
        return p.Steps[step].Changes.Single(c => c.Field == field);
    }
}