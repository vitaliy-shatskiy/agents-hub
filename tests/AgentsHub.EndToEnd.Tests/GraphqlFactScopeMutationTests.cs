using AgentsHub.Core;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactScopeKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Mutation answers in the caller's scope, a capped chain and three mutations of one operation.</summary>
public sealed class GraphqlFactScopeMutationTests
{
    // a write is answered in the caller's scope, or bare when it moved the fact out of that scope or named none
    [Fact]
    public async Task MutationAnswers_InTheCallersScope_OrBare()
    {
        var s = await SeedAsync(WorkTerm);
        await using var h = s.Hub;
        const string Bare =
            "movedOut text orgName project { key } cards { slug } cardCount owner fileOwnedPath source { kind ref } supersedes { displayId } "
            + "chain { older { displayId } newer { displayId } capped } conflict { notice } staleReasons history { totalCount }";
        var node = await h.QueryAsync("query($l: String!) { fact(displayId: $l, scope: { project: \"WK\" }) { id } }",
            new { l = s[Shared].DisplayId });
        NoErrors(node);

        var verified = await h.QueryAsync("mutation($id: ID!) { markFactVerified(id: $id) { " + Bare + " } }",
            new { id = node!["data"]!["fact"]!["id"]!.GetValue<string>() });

        NoErrors(verified);
        var v = verified!["data"]!["markFactVerified"]!;
        Assert.True(v["movedOut"]!.GetValue<bool>());
        Assert.Equal((Shared, "Acme"), (v["text"]!.GetValue<string>(), v["orgName"]!.GetValue<string>()));
        Assert.Empty(v["cards"]!.AsArray());
        Assert.Equal((0, "NONE"), (v["cardCount"]!.GetValue<int>(), v["owner"]!.GetValue<string>()));
        Assert.Null(v["fileOwnedPath"]);
        Assert.Null(v["source"]!["ref"]);
        Assert.Null(v["conflict"]);
        Assert.Equal(0, v["history"]!["totalCount"]!.GetValue<int>());
        Assert.DoesNotContain("shared-b", verified.ToJsonString(), StringComparison.OrdinalIgnoreCase);

        // a personal fact a work term moves: the new fact answers bare, the superseded one in the caller's scope
        var personal = await MemoryOf(h).AddFactAsync(
            new NewFact(await OrgAsync(h, MemoryHub.PersonalOrg), null, FactType.User, "The owner deploys on Fridays."),
            ChangeContext.Owner, Ct);
        var mine = await h.QueryAsync("query($d: String!) { fact(displayId: $d, scope: { }) { id revision } }",
            new { d = personal.DisplayId });
        NoErrors(mine);
        var moved = await h.QueryAsync(
            "mutation($id: ID!, $r: Long!, $p: FactPatchInput!, $s: FactScopeInput!) { updateFact(id: $id, revision: $r, patch: $p, scope: $s) "
            + "{ fact { " + Bare + " } superseded { movedOut displayId chain { newer { displayId } } } } }",
            new
            {
                id = mine!["data"]!["fact"]!["id"]!.GetValue<string>(),
                r = mine["data"]!["fact"]!["revision"]!.GetValue<long>(),
                p = new { text = "The owner deploys Contoso on Fridays." }, s = new { }
            });

        NoErrors(moved);
        var written = moved!["data"]!["updateFact"]!;
        Assert.True(written["fact"]!["movedOut"]!.GetValue<bool>());
        Assert.Equal(("The owner deploys Contoso on Fridays.", "Acme"),
            (written["fact"]!["text"]!.GetValue<string>(), written["fact"]!["orgName"]!.GetValue<string>()));
        Assert.Null(written["fact"]!["supersedes"]);
        Assert.Empty(written["fact"]!["chain"]!["older"]!.AsArray());
        Assert.False(written["superseded"]!["movedOut"]!.GetValue<bool>());
        Assert.Equal(personal.DisplayId, written["superseded"]!["displayId"]!.GetValue<string>());
        // the caller's scope does not see the successor: its chain shows none
        Assert.Empty(written["superseded"]!["chain"]!["newer"]!.AsArray());
    }

    [Fact]
    public async Task Chain_Capped_CountsOnlyTheScopesLinks()
    {
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions { Args = [WorkTerm] });
        var actions = h.Services.GetRequiredService<MemoryActions>();
        var p1 = await MemoryOf(h).AddFactAsync(
            new NewFact(await OrgAsync(h, MemoryHub.PersonalOrg), null, FactType.User, "The owner deploys on Fridays."),
            ChangeContext.Owner, Ct);
        var w1 = await actions.UpdateFactAsync(new FactRef(p1.Id),
            new FactPatch("The owner deploys Contoso on Fridays."), p1.Revision, null, ChangeContext.Owner, Ct);
        var w2 = await actions.UpdateFactAsync(new FactRef(w1.Id),
            new FactPatch("The owner deploys Contoso on Mondays."), w1.Revision, null, ChangeContext.Owner, Ct);
        Assert.NotEqual(p1.OrgId, w2.OrgId);

        var body = await h.QueryAsync(
            "query($d: String!) { one: fact(displayId: $d, scope: { org: \"Acme\" }) { chain(cap: 1) { older { displayId } capped } } "
            + "all: fact(displayId: $d, scope: { org: \"Acme\" }) { chain { older { displayId } capped } } }",
            new { d = w2.DisplayId });

        NoErrors(body);
        Assert.Equal([w1.DisplayId],
            body!["data"]!["one"]!["chain"]!["older"]!.AsArray().Select(f => f!["displayId"]!.GetValue<string>()));
        Assert.False(body["data"]!["one"]!["chain"]!["capped"]!.GetValue<bool>());
        Assert.False(body["data"]!["all"]!["chain"]!["capped"]!.GetValue<bool>());
    }

    // the second mutation of one operation must not answer from what the first answer read
    [Fact]
    public async Task ThreeMutations_OneOperation_EachAnswersWhatItWrote()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var acme = new { org = "Acme" };
        var (m, x) = (await MemoryOf(h).GetFactAsync(new FactRef(s[M].Id), Ct),
            await MemoryOf(h).GetFactAsync(new FactRef(s[X].Id), Ct));

        var body = await h.QueryAsync(
            "mutation($m: ID!, $r: Long!, $r2: Long!, $x: ID!, $rx: Long!, $s: FactScopeInput!) { "
            + "one: updateFact(id: $m, revision: $r, patch: { kind: \"rule\" }, scope: $s) { fact { kind revision cards { slug facts } } } "
            + "two: retireFact(id: $x, revision: $rx, scope: $s) { fact { freshness } } "
            + "three: updateFact(id: $m, revision: $r2, patch: { kind: \"habit\" }, scope: $s) { fact { kind revision cards { slug facts } } } }",
            new
            {
                m = FactId(m.DisplayId), r = m.Revision, r2 = m.Revision + 1, x = FactId(x.DisplayId), rx = x.Revision,
                s = acme
            });

        NoErrors(body);
        var (one, three) = (body!["data"]!["one"]!["fact"]!, body["data"]!["three"]!["fact"]!);
        Assert.Equal(("rule", m.Revision + 1), (one["kind"]!.GetValue<string>(), one["revision"]!.GetValue<long>()));
        Assert.Equal(("mixed", 2),
            (Assert.Single(one["cards"]!.AsArray())!["slug"]!.GetValue<string>(),
                one["cards"]![0]!["facts"]!.GetValue<int>()));
        Assert.Equal("RETIRED", body["data"]!["two"]!["fact"]!["freshness"]!.GetValue<string>());
        Assert.Equal(("habit", m.Revision + 2),
            (three["kind"]!.GetValue<string>(), three["revision"]!.GetValue<long>()));
        Assert.Equal(("mixed", 1),
            (Assert.Single(three["cards"]!.AsArray())!["slug"]!.GetValue<string>(),
                three["cards"]![0]!["facts"]!.GetValue<int>()));
    }
}
