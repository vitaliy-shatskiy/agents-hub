using AgentsHub.Storage;
using Grpc.Core;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Whose organisation a card's fact gets, who may import, and what switched-off features leave alone.</summary>
public sealed class MemoryCoreOrganisationTests : MemoryCoreTestBase
{
    [Fact]
    public async Task FactAdd_ToAWorkCard_FromAPersonalDirectory_IsWork()
    {
        var s = await StartWithAWorkCardAsync();

        var added = (await Memory(s)
            .FactAdd(
                new FactAddRequest
                {
                    Envelope = AgentAt(Repo), Type = "project", Text = "Region two starts in spring.",
                    Card = "client-rollout"
                }, Call())).Fact;

        Assert.Equal(("Acme", ""), (added.Org, added.ProjectKey));
        Assert.Equal("Acme", await CardOrgAsync("client-rollout"));
    }

    [Fact]
    public async Task FactAdd_ToACard_TakesTheCardsOrganisation_NeverTheDirectorys()
    {
        var s = await StartWithAWorkCardAsync();
        var m = Memory(s);

        // from a work project into a personal card: refused, the content is work and the card personal
        var facts = await ScalarAsync("SELECT count(*) FROM mem_Fact");
        foreach (var project in new[] { "", "DM", "WK" })
        {
            var refused = await Assert.ThrowsAsync<RefusedException>(() => m.FactAdd(
                new FactAddRequest
                {
                    Envelope = AgentAt(WorkRepo), Type = "feedback", Text = "Keep builds quiet at night.",
                    Card = "build-etiquette", ProjectKey = project
                }, Call()));
            Assert.Contains("read-only here", refused.Message, StringComparison.Ordinal);
        }

        Assert.Equal(facts, await ScalarAsync("SELECT count(*) FROM mem_Fact"));
        Assert.Equal("Personal", await CardOrgAsync("build-etiquette"));

        // from a personal project into the personal card, as ever: the card's organisation
        var fromMine =
            (await m.FactAdd(
                new FactAddRequest
                {
                    Envelope = AgentAt(Repo), Type = "feedback", Text = "Keep builds quiet at night.",
                    Card = "build-etiquette"
                }, Call())).Fact;
        Assert.Equal("Personal", fromMine.Org);
        Assert.Equal("Personal", await CardOrgAsync("build-etiquette"));

        // into a work card from its work project
        var inWork =
            (await m.FactAdd(
                new FactAddRequest
                {
                    Envelope = AgentAt(WorkRepo), Type = "project", Text = "Region two starts in spring.",
                    Card = "client-rollout"
                }, Call())).Fact;
        Assert.Equal("Acme", inWork.Org);

        // from a directory of no project: the card names the organisation, so no project is needed
        var fromNowhere =
            (await m.FactAdd(
                new FactAddRequest
                {
                    Envelope = AgentAt(Path.Combine(Root, "elsewhere")), Type = "project",
                    Text = "Region three follows.", Card = "client-rollout"
                }, Call())).Fact;
        Assert.Equal("Acme", fromNowhere.Org);
    }

    [Fact]
    public async Task FactAdd_CardAndProjectGiven_TakesTheStricter()
    {
        var s = await StartWithAWorkCardAsync();
        var m = Memory(s);

        // a work project named beside a flipped personal card: refused, the hub never writes work text into that file
        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            m.FactAdd(
                new FactAddRequest
                {
                    Envelope = AgentAt(Repo), Type = "feedback", Text = "Quiet hours hold for client builds.",
                    Card = "build-etiquette", ProjectKey = "WK"
                }, Call()));
        Assert.Contains("only personal directories show", refused.Message, StringComparison.Ordinal);
        Assert.Equal("Personal", await CardOrgAsync("build-etiquette"));

        // a personal project named beside a work card: still work
        var held = (await m.FactAdd(
            new FactAddRequest
            {
                Envelope = AgentAt(WorkRepo), Type = "project", Text = "Region four is last.", Card = "client-rollout",
                ProjectKey = "DM"
            }, Call())).Fact;
        Assert.Equal("Acme", held.Org);
    }

    [Fact]
    public async Task RoundTrip_OfNoDirectory_ListsOnlyWhatTheScopeSees()
    {
        // a round trip walks only the directories the caller's scope sees
        var s = await StartWithAWorkCardAsync();
        var m = Memory(s);
        Assert.Equal(1, (await m.RoundTrip(new RoundTripRequest { Envelope = AgentAt(Repo) }, Call())).Directories);
        var work = await m.RoundTrip(new RoundTripRequest { Envelope = AgentAt(Repo), Org = "Acme" }, Call());
        Assert.Equal(1, work.Directories);
        Assert.Equal(2,
            (await m.RoundTrip(new RoundTripRequest { Envelope = AgentAt(Repo), ProjectKey = "WK" }, Call()))
            .Directories);
        Assert.Equal(2, (await m.RoundTrip(new RoundTripRequest { Envelope = AgentAt(WorkRepo) }, Call())).Directories);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MemoryImport_NotTheOwner_Refused_WritesNothing(bool dryRun)
    {
        // the envelope says owner; the transport does not
        var s = await StartAsync(new FixedCaller());
        var m = Memory(s);

        var refused = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new MemoryImportRequest { Envelope = Owner, DryRun = dryRun }, m.MemoryImport));

        Assert.Equal(StatusCode.FailedPrecondition, refused.StatusCode);
        Assert.Contains("only the owner", refused.Status.Detail);
        Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM mem_Card"));
    }

    [Fact]
    public async Task MemoryReport_NotTheOwner_Refused_VerifyStaysOpen()
    {
        var caller = new FixedCaller { Owner = true };
        var s = await StartAsync(caller);
        var m = Memory(s);
        await m.MemoryImport(new MemoryImportRequest { Envelope = Owner }, Call());
        caller.Owner = false;

        var refused = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new MemoryReportRequest { Envelope = Owner }, m.MemoryReport));

        Assert.Equal(StatusCode.FailedPrecondition, refused.StatusCode);
        Assert.Contains("only the owner", refused.Status.Detail);
        // a verify only reads: any agent may ask whether the hub and the files agree
        Assert.Equal(1, (await m.MemoryVerify(new MemoryImportRequest { Envelope = AgentAt(Repo) }, Call())).Cards);
    }
}
