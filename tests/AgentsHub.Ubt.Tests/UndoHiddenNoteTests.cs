using static AgentsHub.Ubt.Tests.UndoKit;

namespace AgentsHub.Ubt.Tests;

public sealed class UndoHiddenNoteTests
{
    [Fact]
    public async Task Undo_NoteCreate_HiddenFromNotesAndSearch_RedoShows()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a");
        await h.Ubt.AddNoteAtAsync(new TaskRef("DM-1"), "zebracorn", t.Revision, Site, Ct);

        await ApplyAsync(h);
        var hidden = await h.Ubt.NotesPageAsync(new TaskRef("DM-1"), 0, 10, Ct);
        var found = await h.Ubt.FindPageAsync("zebracorn", "DM", 5, Ct);
        await ApplyAsync(h, 1, UndoDirection.Redo);

        Assert.Equal((0, 0), (hidden.Notes.Count, hidden.Total));
        Assert.Empty(found.Hits);
        Assert.Single(await h.Ubt.NotesAsync(new TaskRef("DM-1"), Ct));
        Assert.Equal("zebracorn",
            Assert.Single((await h.Ubt.NotesPageAsync(new TaskRef("DM-1"), 0, 10, Ct)).Notes).Text);
    }

    [Fact]
    public async Task Undo_NoteHidden_FromWaiting()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a");
        t = await h.Ubt.SetLabelAtAsync(new TaskRef("DM-1"), "needs-owner", true, t.Revision, Agent, Ct);
        await h.Ubt.AddNoteAtAsync(new TaskRef("DM-1"), "context", t.Revision, Site, Ct);

        await ApplyAsync(h);

        var item = Assert.Single((await h.Ubt.WaitingAsync(new TaskFilter(), null, 10, Ct)).Items);
        Assert.NotEqual("context", item.Question);
        Assert.NotEqual("context", item.ContextNote);
    }

    [Fact]
    public async Task History_ShowsHiddenNote_AndMarksUndoAndRedo()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a", Priority.P1);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P2), t.Revision, Site,
            Ct);
        await h.Ubt.AddNoteAtAsync(new TaskRef("DM-1"), "mine", t.Revision, Site, Ct);

        await ApplyAsync(h, 2);
        await ApplyAsync(h, 2, UndoDirection.Redo);

        var items = (await h.Ubt.TaskHistoryAsync(new TaskRef("DM-1"), null, 50, null, null, Ct)).Items;
        Assert.Contains(items, i => i.Kind == "note" && i.Op == "hidden" && i.Marker == "undo");
        Assert.Contains(items,
            i => i.Kind == "task" && i.Marker == "undo" && i.Changes.Any(c => c.Field == "priority" && c.To == "P1"));
        Assert.Contains(items, i => i.Kind == "note" && i.Op == "shown" && i.Marker == "redo");
        Assert.Contains(items, i => i.Kind == "note" && i.Op == "create" && i.Marker is null);
    }
}