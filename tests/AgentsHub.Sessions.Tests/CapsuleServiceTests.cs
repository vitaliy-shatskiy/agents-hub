using static AgentsHub.Sessions.Tests.SessionTestHost;

namespace AgentsHub.Sessions.Tests;

public class CapsuleServiceTests
{
    private static readonly string Repo = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "aghub-capsule-sandbox"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<SessionTestHost> SeededAsync()
    {
        var h = await CreateAsync();
        var org = await h.Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, Ct);
        await h.Ubt.CreateProjectAsync(org, "DM", "Demo Project", ChangeContext.Owner, Ct);
        await h.Ubt.AddRepoAsync("DM", Repo, ChangeContext.Owner, Ct);
        return h;
    }

    [Fact]
    public async Task Capsule_SectionsComeInDecidedOrder_ReadyIsTheTopFiveByPriorityThenNumber()
    {
        await using var h = await SeededAsync();
        Priority[] priorities =
            [Priority.P3, Priority.P1, Priority.P2, Priority.P0, Priority.P2, Priority.P4, Priority.P1, Priority.P2];
        for (var i = 0; i < priorities.Length; i++)
            await h.Ubt.CreateTaskAsync(new NewTask("DM", $"t{i + 1}", Priority: priorities[i], Acceptance: "AC1"),
                ChangeContext.Owner, Ct);
        await h.Ubt.ClaimAsync(TaskRef.Parse("DM-8"), false, Agent(S1), Ct);
        var request = new CapsuleRequest(S1, Repo, [new WorktreeInfo(Path.Combine(Repo, "wt-3"), "fix/3-thing")]);

        var text = (await h.Sessions.StartAsync(request, Agent(S1), Ct)).Text;

        Assert.Equal(["DM-4,P0,null,t4", "DM-2,P1,null,t2", "DM-7,P1,null,t7", "DM-3,P2,null,t3", "DM-5,P2,null,t5"],
            Rows(text, "ready"));
        Assert.StartsWith("DM-8,in_progress,", Assert.Single(Rows(text, "mine")));
        var order = new[] { "capsule:", "changed[", "mine[", "ready[5]", "worktrees[1]", "pointers:" }
            .Select(s => text.IndexOf(s, StringComparison.Ordinal)).ToList();
        Assert.All(order, i => Assert.True(i >= 0, text));
        Assert.Equal(order.Order(), order);
    }

    [Fact]
    public async Task Capsules_OfAnOversizedProject_StayWithinTheCap()
    {
        await using var h = await SeededAsync();
        for (var i = 1; i <= 40; i++)
        {
            await h.Ubt.CreateTaskAsync(new NewTask("DM", $"t{i:D2} " + new string('x', 50)), ChangeContext.Owner, Ct);
            if (i % 2 == 0)
                await h.Ubt.ClaimAsync(TaskRef.Parse($"DM-{i}"), false, Agent(S2), Ct);
        }

        var peek = await h.Sessions.PeekAsync(At(S1, Repo), Ct);
        var start = await h.Sessions.StartAsync(At(S1, Repo), Agent(S1), Ct);

        Assert.True(peek.Truncated);
        Assert.InRange(peek.Text.Length, 1, CapsuleLimits.Cap);
        Assert.True(start.Truncated);
        Assert.InRange(start.Text.Length, 1, CapsuleLimits.Cap - CapsuleLimits.StaleReserve);
    }
}