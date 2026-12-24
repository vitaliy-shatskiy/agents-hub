using System.Globalization;
using AgentsHub.Ubt.Import;

namespace AgentsHub.Ubt.Tests;

public class ImportSeqTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ImportRow Row(int number)
    {
        return new ImportRow(number, "backlog", number.ToString(CultureInfo.InvariantCulture), "Task",
            ItemStatus.Open, $"imported {number}", null, null, null,
            null, [], ["a note"], []);
    }

    [Fact]
    public async Task Import_ReturnsTheSeqOfItsOwnLastChange()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var project = await h.SeedAsync();

        var result = await h.Ubt.ImportAsync("DM", [Row(1), Row(2)], false, ChangeContext.Owner, Ct);

        Assert.Equal(2, result.Created);
        Assert.Equal((await h.LogAsync()).Last(r => r.ProjectId == project.Id).Seq, result.LastSeq);
        var before = (await h.LogAsync()).Count;
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "after the import"), ChangeContext.Owner, Ct);
        Assert.All((await h.LogAsync()).Skip(before), r => Assert.True(r.Seq > result.LastSeq));
    }

    [Fact]
    public async Task NothingCreated_NoSeq()
    {
        await using var h = await UbtTestHost.CreateAsync();
        await h.SeedAsync();

        var dry = await h.Ubt.ImportAsync("DM", [Row(1)], true, ChangeContext.Owner, Ct);
        await h.Ubt.ImportAsync("DM", [Row(1)], false, ChangeContext.Owner, Ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "after the import"), ChangeContext.Owner, Ct);
        var repeat = await h.Ubt.ImportAsync("DM", [Row(1)], false, ChangeContext.Owner, Ct);
        var conflict = await h.Ubt.ImportAsync("DM", [Row(1) with { Title = "another" }, Row(3)], false,
            ChangeContext.Owner, Ct);

        Assert.Equal((1, 0L), (dry.Created, dry.LastSeq));
        Assert.Equal((0, 1, 0L), (repeat.Created, repeat.AlreadyPresent, repeat.LastSeq));
        Assert.Equal((1, 0L), (conflict.Conflicts.Count, conflict.LastSeq));
    }

    [Fact]
    public async Task SecondImport_ReturnsItsOwnSeq_PastWhatCameBetween()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var project = await h.SeedAsync();
        var first = await h.Ubt.ImportAsync("DM", [Row(1)], false, ChangeContext.Owner, Ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "between"), ChangeContext.Owner, Ct);

        var second = await h.Ubt.ImportAsync("DM", [Row(1), Row(5)], false, ChangeContext.Owner, Ct);

        Assert.Equal((1, 1), (second.Created, second.AlreadyPresent));
        Assert.True(second.LastSeq > first.LastSeq);
        Assert.Equal((await h.LogAsync()).Last(r => r.ProjectId == project.Id).Seq, second.LastSeq);
    }
}