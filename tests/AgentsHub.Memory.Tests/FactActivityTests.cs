using AgentsHub.Memory.Domain;

namespace AgentsHub.Memory.Tests;

public class FactActivityTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Agent = new("s-1234567890", null, null, "claude", null);

    private static async Task<(long Personal, long Edited, long Retired, long Work, long Wording)> SeedAsync(
        MemoryTestHost h)
    {
        var personal = (await h.Memory.AddFactAsync(new NewFact(h.Personal, null, FactType.Reference, "zeta mine"),
            Agent, None)).Id;
        var edited = (await h.Memory.AddFactAsync(new NewFact(h.Personal, null, FactType.Reference, "zeta old"),
            Agent, None)).Id;
        var retired = (await h.Memory.AddFactAsync(new NewFact(h.Personal, null, FactType.Reference, "zeta gone"),
            Agent, None)).Id;
        var work = (await h.Memory.AddFactAsync(new NewFact(h.Work, null, FactType.Reference, "zeta of work"),
            Agent, None)).Id;
        var revision = (await h.Memory.GetFactAsync(new FactRef(edited), None)).Revision;
        var wording = (await h.Memory.UpdateFactAsync(new FactRef(edited), new FactPatch(Why: "a reason"), revision,
            Agent, None)).Id;
        await h.Memory.RetireFactAsync(new FactRef(retired), null, Agent, None);
        return (personal, edited, retired, work, wording);
    }

    private static string Show(FactChange c)
    {
        return $"{c.DisplayId} {c.What} by {c.By}";
    }

    [Fact]
    public async Task FactActivity_PersonalScope_ItsRowsNewestFirst_NoWorkFact()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (personal, edited, retired, work, wording) = await SeedAsync(h);

        var page = await h.Memory.FactActivityAsync(OrgScope.PersonalOnly, null, 50, None);

        Assert.Equal(
        [
            $"{new FactRef(retired)} fact retired by s:s-123456", $"{new FactRef(edited)} fact superseded by s:s-123456",
            $"{new FactRef(wording)} fact edited: a new wording of {new FactRef(edited)} by s:s-123456",
            $"{new FactRef(retired)} new fact by s:s-123456", $"{new FactRef(edited)} new fact by s:s-123456",
            $"{new FactRef(personal)} new fact by s:s-123456"
        ], page.Changes.Select(Show), StringComparer.Ordinal);
        Assert.False(page.More);
        Assert.DoesNotContain(page.Changes, c => string.Equals(c.DisplayId, new FactRef(work).ToString(), StringComparison.Ordinal));
        Assert.True(page.Changes.Zip(page.Changes.Skip(1)).All(p => p.First.Seq > p.Second.Seq));
    }

    [Fact]
    public async Task FactActivity_WorkScope_OnlyTheWorkFact()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, _, _, work, _) = await SeedAsync(h);

        var page = await h.Memory.FactActivityAsync(OrgScope.Organisation(h.Work), null, 50, None);

        Assert.Equal([$"{new FactRef(work)} new fact by s:s-123456"], page.Changes.Select(Show), StringComparer.Ordinal);
    }

    [Fact]
    public async Task FactActivity_Paged_BeforeTheLastSeq_NextRowsAndNoRepeat()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        await SeedAsync(h);
        var all = await h.Memory.FactActivityAsync(OrgScope.PersonalOnly, null, 50, None);

        var first = await h.Memory.FactActivityAsync(OrgScope.PersonalOnly, null, 2, None);
        var second = await h.Memory.FactActivityAsync(OrgScope.PersonalOnly, first.Changes[^1].Seq, 2, None);

        Assert.True(first.More);
        Assert.Equal(all.Changes.Take(4).Select(c => c.Seq), first.Changes.Concat(second.Changes).Select(c => c.Seq));
        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.FactActivityAsync(OrgScope.PersonalOnly, null, 0, None));
    }
}
