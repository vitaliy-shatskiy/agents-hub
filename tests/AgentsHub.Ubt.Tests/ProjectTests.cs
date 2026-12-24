using Microsoft.EntityFrameworkCore.Migrations;

namespace AgentsHub.Ubt.Tests;

public class ProjectTests
{
    [Fact]
    public async Task AddProject_ReusesOrgByName_AndRegistersRepo()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var cs = await h.Ubt.AddProjectAsync(
            new NewProject("Personal", DataClass.Personal, "DM", "Demo Project", @"C:\work\sandbox"),
            ChangeContext.Owner, ct);
        var ah = await h.Ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "AG", "Agents Hub"),
            ChangeContext.Owner, ct);
        Assert.Equal(cs.OrgId, ah.OrgId);
        Assert.True(cs.Confirmed);
        Assert.Equal("DM", (await h.Ubt.ProjectForPathAsync(@"C:\work\sandbox\src", ct))!.Key);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.AddProjectAsync(new NewProject("Personal", DataClass.Work, "WK", "Work thing"), ChangeContext.Owner,
                ct));
    }

    [Fact]
    public async Task AddProject_RepoTaken_WritesNothing()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.Ubt.AddProjectAsync(
            new NewProject("Personal", DataClass.Personal, "DM", "Demo Project", @"C:\work\sandbox"),
            ChangeContext.Owner, ct);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.AddProjectAsync(new NewProject("Other", DataClass.Personal, "AG", "Agents Hub", @"C:\work\sandbox"),
                ChangeContext.Owner, ct));
        Assert.Equal(["DM"], (await h.Ubt.ProjectsAsync(ct)).Select(p => p.Key));
        Assert.Equal(1, await h.Db.ScalarAsync("SELECT count(*) FROM ubt_Org"));
    }

    [Fact]
    public async Task ConcurrentCreates_GetDistinctConsecutiveNumbers()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var created = await Task.WhenAll(Enumerable.Range(0, 50)
            .Select(i => h.Ubt.CreateTaskAsync(new NewTask("DM", $"t{i}"), ChangeContext.Owner, ct)));
        Assert.Equal(Enumerable.Range(1, 50), created.Select(t => int.Parse(t.DisplayId["DM-".Length..])).Order());
    }

    [Fact]
    public async Task ProjectForPath_LongestAncestorWins_CaseInsensitive()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var org = await h.Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(org, "DM", "Demo Project", ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(org, "AG", "Agents Hub", ChangeContext.Owner, ct);
        await h.Ubt.AddRepoAsync("DM", @"C:\work\sandbox", ChangeContext.Owner, ct);
        await h.Ubt.AddRepoAsync("AG", @"C:\work\sandbox\hub", ChangeContext.Owner, ct);
        Assert.Equal("AG", (await h.Ubt.ProjectForPathAsync(@"c:\WORK\sandbox\hub\src", ct))!.Key);
        Assert.Equal("DM", (await h.Ubt.ProjectForPathAsync(@"C:\work\sandbox\docs", ct))!.Key);
        Assert.Null(await h.Ubt.ProjectForPathAsync(@"C:\work\sandboxed", ct));
    }

    [Fact]
    public async Task RepoProjects_ScopeOrgsOnly()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var personal = await h.Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, ct);
        var work = await h.Ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(personal, "DM", "Demo Project", ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(work, "WK", "Work", ChangeContext.Owner, ct);
        await h.Ubt.AddRepoAsync("DM", @"C:\work\sandbox", ChangeContext.Owner, ct);
        await h.Ubt.AddRepoAsync("DM", @"C:\work\sandbox-two", ChangeContext.Owner, ct);
        await h.Ubt.AddRepoAsync("WK", @"C:\work\acme", ChangeContext.Owner, ct);

        Assert.Equal([(@"C:\work\sandbox", "DM"), (@"C:\work\sandbox-two", "DM")],
            (await h.Ubt.RepoProjectsAsync([personal], ct)).Select(r => (r.Path, r.ProjectKey)).Order());
        Assert.Equal([(@"C:\work\acme", "WK")],
            (await h.Ubt.RepoProjectsAsync([work], ct)).Select(r => (r.Path, r.ProjectKey)));
        Assert.Equal(3, (await h.Ubt.RepoProjectsAsync([personal, work], ct)).Count);
        Assert.Empty(await h.Ubt.RepoProjectsAsync([], ct));
    }

    [Fact]
    public async Task RepoProjects_AndProjectForPath_OneRule()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var org = await h.Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(org, "DM", "Demo Project", ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(org, "AG", "Agents Hub", ChangeContext.Owner, ct);
        await h.Ubt.AddRepoAsync("DM", @"C:\work\sandbox", ChangeContext.Owner, ct);
        await h.Ubt.AddRepoAsync("AG", @"C:\work\sandbox\hub", ChangeContext.Owner, ct);
        var repos = await h.Ubt.RepoProjectsAsync([org], ct);

        foreach (var path in new[]
                 {
                     @"c:\WORK\sandbox\hub\src", @"C:\work\sandbox\docs", @"C:\work\sandboxed", @"C:\work\sandbox",
                     @"C:\elsewhere"
                 })
            Assert.Equal((await h.Ubt.ProjectForPathAsync(path, ct))?.Key, RepoProjects.KeyFor(path, repos));
        // a graph path key (forward slashes) is the same path
        Assert.Equal("AG", RepoProjects.KeyFor("C:/work/sandbox/hub/src/A.cs", repos));
        Assert.Equal("DM", RepoProjects.KeyFor("c:/work/sandbox/docs/spec.md", repos));
        Assert.Null(RepoProjects.KeyFor("C:/work/sandboxed/x.md", repos));
    }

    [Fact]
    public async Task AddRepo_SamePathOtherCase_IsRefused()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.AddRepoAsync("DM", @"C:\work\sandbox\", ChangeContext.Owner, ct);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.AddRepoAsync("DM", @"c:\WORK\sandbox", ChangeContext.Owner, ct));
        Assert.Equal("DM", (await h.Ubt.ProjectForPathAsync(@"C:\work\sandbox", ct))!.Key);
    }

    [Fact]
    public async Task CreateProject_BadOrDuplicateKey_IsRefused()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var p = await h.SeedAsync();
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.CreateProjectAsync(p.OrgId, "dm", "lower", ChangeContext.Owner, ct));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.CreateProjectAsync(p.OrgId, "DM", "again", ChangeContext.Owner, ct));
        Assert.Equal(["DM"], (await h.Ubt.ProjectsAsync(ct)).Select(x => x.Key));
    }

    [Fact]
    public async Task Migration_UsesItsOwnHistoryTable()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var migrations = typeof(UbtService).Assembly.GetTypes().Count(t => t.IsSubclassOf(typeof(Migration)));
        Assert.Equal(migrations, await h.Db.ScalarAsync("SELECT COUNT(*) FROM __ef_ubt"));
    }
}