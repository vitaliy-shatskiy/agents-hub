namespace AgentsHub.Ubt.Tests;

public class ListPageTests
{
    [Fact]
    public async Task ListPage_CountsWhatTheLimitLeftOut()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        foreach (var i in Enumerable.Range(1, 5))
            await h.Ubt.CreateTaskAsync(new NewTask("DM", $"t{i}"), ChangeContext.Owner, ct);
        await h.Ubt.SetStatusAsync(new TaskRef("DM-5"), ItemStatus.Done, null, null, ChangeContext.Owner, ct);

        var first = await h.Ubt.ListPageAsync(new TaskQuery("DM", [ItemStatus.Open], null, 2), ct);
        var last = await h.Ubt.ListPageAsync(new TaskQuery("DM", [ItemStatus.Open], null, 2, 2), ct);

        Assert.Equal(("DM-1 DM-2", 2), (string.Join(' ', first.Tasks.Select(t => t.DisplayId)), first.Remaining));
        Assert.Equal(("DM-3 DM-4", 0), (string.Join(' ', last.Tasks.Select(t => t.DisplayId)), last.Remaining));
    }

    [Fact]
    public async Task List_AcrossProjects_SameNumber_NoSkip()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var work = await h.Ubt.CreateOrgAsync("Work", DataClass.Work, ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(work, "AG", "Agents Hub", ChangeContext.Owner, ct);
        foreach (var key in new[] { "DM", "AG" })
            foreach (var i in Enumerable.Range(1, 3))
                await h.Ubt.CreateTaskAsync(new NewTask(key, $"{key} {i}"), ChangeContext.Owner, ct);

        var seen = new List<string>();
        var (number, id) = (0L, 0L);
        while (true)
        {
            var page = await h.Ubt.ListPageAsync(new TaskQuery(null, null, null, 3, number, AfterId: id), ct);
            seen.AddRange(page.Tasks.Select(t => t.DisplayId));
            if (page.Remaining == 0)
                break;
            (number, id) = (TaskKey.Of(page.Tasks[^1]).Number, page.Tasks[^1].Id);
        }

        Assert.Equal(["DM-1", "AG-1", "DM-2", "AG-2", "DM-3", "AG-3"], seen);
    }

    [Fact]
    public async Task ListPage_Grep_MatchesTitleOrDescription_IgnoringAsciiCase_LiteralWildcards()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "Pipe ACL check"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "other", Description: "the pipe opens late"), ChangeContext.Owner,
            ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "100% done_ish"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "unrelated"), ChangeContext.Owner, ct);

        var pipe = await h.Ubt.ListPageAsync(new TaskQuery("DM", null, null, Grep: "PIPE"), ct);
        var percent = await h.Ubt.ListPageAsync(new TaskQuery("DM", null, null, Grep: "0%"), ct);
        var underscore = await h.Ubt.ListPageAsync(new TaskQuery("DM", null, null, Grep: "e_i"), ct);
        var wildcard = await h.Ubt.ListPageAsync(new TaskQuery("DM", null, null, Grep: "%"), ct);

        Assert.Equal(["DM-1", "DM-2"], pipe.Tasks.Select(t => t.DisplayId));
        Assert.Equal(["DM-3"], percent.Tasks.Select(t => t.DisplayId));
        Assert.Equal(["DM-3"], underscore.Tasks.Select(t => t.DisplayId));
        Assert.Equal(["DM-3"], wildcard.Tasks.Select(t => t.DisplayId));
    }
}