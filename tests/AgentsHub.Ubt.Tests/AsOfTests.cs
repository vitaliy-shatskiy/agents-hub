using System.Text.Json;

namespace AgentsHub.Ubt.Tests;

public class AsOfTests
{
    [Fact]
    public async Task TaskAsOf_ReturnsTheVersionValidAtThatInstant()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-06T08:00:00Z"));
        await using var h = await UbtTestHost.CreateAsync(time);
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var t = await h.Ubt.CreateTaskAsync(new NewTask("DM", "v1"), ChangeContext.Owner, ct);
        time.Advance(TimeSpan.FromMinutes(10));
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("v2"), t.Revision, ChangeContext.Owner, ct);
        Assert.Null(await h.Ubt.TaskAsOfAsync(new TaskRef("DM-1"), DateTimeOffset.Parse("2026-10-06T07:59:59Z"), ct));
        Assert.Equal("v1",
            (await h.Ubt.TaskAsOfAsync(new TaskRef("DM-1"), DateTimeOffset.Parse("2026-10-06T08:05:00Z"), ct))!.Title);
        Assert.Equal("v2",
            (await h.Ubt.TaskAsOfAsync(new TaskRef("DM-1"), DateTimeOffset.Parse("2026-10-06T08:10:00Z"), ct))!.Title);
    }

    [Fact]
    public async Task TaskAsOf_RoundTripsEveryField()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-06T08:00:00Z"));
        await using var h = await UbtTestHost.CreateAsync(time);
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var t = await h.Ubt.CreateTaskAsync(
            new NewTask("DM", "a", "Bug", Priority.P1, TaskSize.M, "d", Acceptance: "AC1"), ChangeContext.Owner, ct);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"),
            new TaskPatch(Hours: 1.5m, DueAt: DateTimeOffset.Parse("2026-11-01T00:00:00Z")), t.Revision,
            ChangeContext.Owner, ct);
        t = await h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, ChangeContext.Owner with { Session = "s1" }, ct);

        var asOf = await h.Ubt.TaskAsOfAsync(new TaskRef("DM-1"), time.GetUtcNow(), ct);

        IReadOnlyList<string> none = [];
        Assert.Equal(t with { Labels = none }, asOf! with { Labels = none });
        Assert.Equal("in_progress",
            JsonElement.Parse((await h.LogAsync()).Last(r => r.Entity == "task").After)
                .GetProperty("status").GetString());
    }
}