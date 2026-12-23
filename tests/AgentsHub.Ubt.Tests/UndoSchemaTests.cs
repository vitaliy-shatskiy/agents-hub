using Microsoft.Data.Sqlite;

namespace AgentsHub.Ubt.Tests;

public sealed class UndoSchemaTests
{
    [Fact]
    public async Task Migration_AddsHiddenFlagsAndUndoTable()
    {
        await using var h = await UbtTestHost.CreateAsync();
        await h.SeedAsync();
        var ct = TestContext.Current.CancellationToken;
        var t = await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.AddNoteAtAsync(new TaskRef("DM-1"), "n", t.Revision, ChangeContext.Owner, ct);

        var note = (await h.LogAsync()).Last(r => r.Entity == "note");

        Assert.Contains("\"hiddenByUndo\":false", note.After, StringComparison.Ordinal);
        await h.ExecAsync(
            "INSERT INTO ubt_Undo (Horizon, UndoWriteId, TargetWriteId, Kind, Fields, At) VALUES (1, NULL, 1, 'undo', '[]', 0)");
        await Assert.ThrowsAnyAsync<SqliteException>(() =>
            h.ExecAsync(
                "INSERT INTO ubt_Undo (Horizon, UndoWriteId, TargetWriteId, Kind, Fields, At) VALUES (1, NULL, 1, 'other', '[]', 0)"));
        Assert.Empty(await h.VerifyLogAsync());
    }
}