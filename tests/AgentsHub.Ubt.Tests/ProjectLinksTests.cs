using System.Globalization;

namespace AgentsHub.Ubt.Tests;

public sealed class ProjectLinksTests
{
    [Fact]
    public async Task ProjectLinks_OnlyFromTasksOfTheProject_LiveOnly_WithEndOrgs()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await UbtTestHost.CreateAsync();
        var personal = (await h.SeedAsync()).OrgId;
        var work = await h.Ubt.CreateOrgAsync("Work", DataClass.Work, ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(work, "AG", "Agents Hub", ChangeContext.Owner, ct);
        for (var i = 0; i < 3; i++)
        {
            await h.Ubt.CreateTaskAsync(new NewTask("DM", $"cs {i}"), ChangeContext.Owner, ct);
            await h.Ubt.CreateTaskAsync(new NewTask("AG", $"ah {i}"), ChangeContext.Owner, ct);
        }

        var crossOrg = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("AG-1"), LinkTypes.Blocks,
            ChangeContext.Owner, ct);
        var removed = await h.Ubt.AddLinkAsync(new TaskRef("DM-2"), new TaskRef("DM-3"), "relates", ChangeContext.Owner,
            ct);
        var inside = await h.Ubt.AddLinkAsync(new TaskRef("DM-3"), new TaskRef("DM-1"), LinkTypes.ParentChild,
            ChangeContext.Owner, ct);
        var intoTheProject = await h.Ubt.AddLinkAsync(new TaskRef("AG-2"), new TaskRef("DM-2"), LinkTypes.WaitsFor,
            ChangeContext.Owner, ct);
        await h.Ubt.RemoveLinkAsync(removed, ChangeContext.Owner, ct);

        var cs = await h.Ubt.ProjectLinksAsync("DM", ct);
        var ah = await h.Ubt.ProjectLinksAsync("AG", ct);

        Assert.Equal([
            new ProjectLink(crossOrg, "DM-1", personal, "AG-1", work, LinkTypes.Blocks),
            new ProjectLink(inside, "DM-3", personal, "DM-1", personal, LinkTypes.ParentChild)
        ], cs);
        Assert.Equal([new ProjectLink(intoTheProject, "AG-2", work, "DM-2", personal, LinkTypes.WaitsFor)], ah);
        var missing = await Assert.ThrowsAsync<NotFoundException>(() => h.Ubt.ProjectLinksAsync("NOPE", ct));
        Assert.Equal("project NOPE not found", missing.Message);
    }

    [Fact]
    public async Task TasksByDisplayId_NowAndAsOf_UnknownLeftOut()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-09T08:00:00Z", CultureInfo.InvariantCulture));
        await using var h = await UbtTestHost.CreateAsync(time);
        await h.SeedAsync();
        var first = await h.Ubt.CreateTaskAsync(new NewTask("DM", "old title"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "second"), ChangeContext.Owner, ct);
        var t0 = time.GetUtcNow();
        time.Advance(TimeSpan.FromMinutes(1));
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("new title"), first.Revision,
            ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "later"), ChangeContext.Owner, ct);

        var now = await h.Ubt.TasksByDisplayIdAsync(["DM-1", "DM-3", "DM-99", "NOPE-1", "garbage", "DM-0"], null, ct);
        var then = await h.Ubt.TasksByDisplayIdAsync(["DM-1", "DM-2", "DM-3"], t0, ct);

        Assert.Equal([("DM-1", "new title"), ("DM-3", "later")], now.Select(t => (t.DisplayId, t.Title)));
        Assert.Equal([("DM-1", "old title"), ("DM-2", "second")], then.Select(t => (t.DisplayId, t.Title)));
    }

    [Fact]
    public async Task TaskOrgs_EachTasksOrganisation_ExactSpellingOnly_UnknownLeftOut()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await UbtTestHost.CreateAsync();
        var personal = (await h.SeedAsync()).OrgId;
        var work = await h.Ubt.CreateOrgAsync("Work", DataClass.Work, ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(work, "AG", "Agents Hub", ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "cs 1"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("AG", "ah 1"), ChangeContext.Owner, ct);

        var orgs = await h.Ubt.TaskOrgsAsync(["DM-1", "AG-1", "DM-01", "dm-1", "DM-99", "NOPE-1", "garbage"], ct);

        Assert.Equal([("AG-1", work), ("DM-1", personal)],
            orgs.OrderBy(o => o.Key, StringComparer.Ordinal).Select(o => (o.Key, o.Value)));
        Assert.Empty(await h.Ubt.TaskOrgsAsync(["DM-01"], ct));
    }
}