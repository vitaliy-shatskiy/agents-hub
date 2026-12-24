namespace AgentsHub.Ubt.Tests;

public class ChangeFeedTests
{
    [Fact]
    public async Task ChangesSince_IsPerProject_Ordered_Bounded()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var cs = await h.SeedAsync();
        var org = (await h.Ubt.ProjectsAsync(ct)).Single().OrgId;
        await h.Ubt.CreateProjectAsync(org, "AG", "Agents Hub", ChangeContext.Owner, ct);
        for (var i = 0; i < 5; i++) await h.Ubt.CreateTaskAsync(new NewTask("DM", $"c{i}"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("AG", "a"), ChangeContext.Owner, ct);
        var b = await h.Ubt.ChangesSinceAsync("DM", 0, 3, ct);
        Assert.True(b.Truncated);
        // the feed is every log row of the project, its own project rows included
        Assert.All(b.Rows, r => Assert.Equal(cs.Id, r.ProjectId));
        Assert.Equal(b.Rows.Select(r => r.Seq).Order(), b.Rows.Select(r => r.Seq));
        var rest = await h.Ubt.ChangesSinceAsync("DM", b.LastSeq, 50, ct);
        Assert.DoesNotContain(rest.Rows, r => r.After.Contains("\"title\":\"a\""));
        Assert.All(rest.Rows, r => Assert.Equal(cs.Id, r.ProjectId));
    }
}