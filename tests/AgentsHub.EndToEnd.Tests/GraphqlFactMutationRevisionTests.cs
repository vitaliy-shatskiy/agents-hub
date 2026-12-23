using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactMutationKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Fact mutations over a stale revision and a work term that moves the fact, each answered in its scope.</summary>
public sealed class GraphqlFactMutationRevisionTests(SharedMemoryHub shared) : IClassFixture<SharedMemoryHub>
{
    // a work term moves the fact to the work organisation: the committed write must not be answered as "no such fact"
    [Fact]
    public async Task Update_WorkTermMovesTheFact_AnsweredInItsOwnScope()
    {
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions { Args = [WorkTerm] });
        var org = (await h.Services.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => o.Name == "Personal")
            .Id;
        var fact = await MemoryOf(h)
            .AddFactAsync(new NewFact(org, null, FactType.User, "The owner deploys on Fridays."), ChangeContext.Owner,
                Ct);
        var personal = new { };
        var (id, revision) = await NodeAsync(h, fact.DisplayId, personal);

        var body = await h.QueryAsync(
            "mutation($id: ID!, $r: Long!, $p: FactPatchInput!, $s: FactScopeInput!) { updateFact(id: $id, revision: $r, patch: $p, scope: $s) "
            + "{ fact { displayId text orgName work } superseded { displayId } } }",
            new { id, r = revision, p = new { text = "The owner deploys Contoso on Fridays." }, s = personal });

        NoErrors(body);
        var written = body!["data"]!["updateFact"]!;
        Assert.Equal(("The owner deploys Contoso on Fridays.", "Acme", true), (
            written["fact"]!["text"]!.GetValue<string>(),
            written["fact"]!["orgName"]!.GetValue<string>(), written["fact"]!["work"]!.GetValue<bool>()));
        Assert.Equal(fact.DisplayId, written["superseded"]!["displayId"]!.GetValue<string>());
        var list = await h.QueryAsync("query { facts(filter: { scope: { } }) { edges { node { displayId } } } }");
        Assert.DoesNotContain(list!["data"]!["facts"]!["edges"]!.AsArray(),
            e => e!["node"]!["displayId"]!.GetValue<string>() == written["fact"]!["displayId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Supersede_StaleRevision_ConflictBeforeTheSameTextRefusal()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = await AddAsync(h, cs.Key, "The kettle is old.");
        var (id, revision) = await NodeAsync(h, fact.DisplayId, cs.Scope);
        var next = await Actions(h).UpdateFactAsync(new FactRef(fact.Id), new FactPatch("The kettle is new."),
            fact.Revision, null, Agent, Ct);

        var body = await h.QueryAsync(Supersede, new { id, r = revision, t = "The kettle is old.", s = cs.Scope });

        Assert.Equal("CONFLICT", Code(body));
        Assert.Equal(next.DisplayId, body!["errors"]![0]!["extensions"]!["successor"]!.GetValue<string>());
    }

    [Fact]
    public async Task Retire_ClosedOutFact_ConflictNamesSuccessor_NothingWritten()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = await AddAsync(h, cs.Key, "The kettle is old.");
        var (id, _) = await NodeAsync(h, fact.DisplayId, cs.Scope);
        var next = await Actions(h).UpdateFactAsync(new FactRef(fact.Id), new FactPatch("The kettle is new."),
            fact.Revision, null, Agent, Ct);
        var current = (await FactAsync(h, fact.Id)).Revision;
        var rows = LogRows(h);

        var body = await h.QueryAsync(Retire, new { id, r = current, s = cs.Scope });

        Assert.Equal("CONFLICT", Code(body));
        Assert.Equal(next.DisplayId, body!["errors"]![0]!["extensions"]!["successor"]!.GetValue<string>());
        Assert.Equal("superseded", body["errors"]![0]!["extensions"]!["closedOut"]!.GetValue<string>());
        Assert.Equal(rows, LogRows(h));
        Assert.Null((await FactAsync(h, next.Id)).ValidTo);
    }

    [Fact]
    public async Task UpdateAndSupersede_ClosedOutFact_AtItsCurrentRevision_ConflictNamesSuccessor_NothingWritten()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = await AddAsync(h, cs.Key, "The kettle is old.");
        var (id, _) = await NodeAsync(h, fact.DisplayId, cs.Scope);
        var next = await Actions(h).UpdateFactAsync(new FactRef(fact.Id), new FactPatch("The kettle is new."),
            fact.Revision, null, Agent, Ct);
        var current = (await FactAsync(h, fact.Id)).Revision;
        var rows = LogRows(h);

        foreach (var (query, vars) in new (string, object)[]
                 {
                     (Update, new { id, r = current, p = new { text = "The kettle is blue." }, s = cs.Scope }),
                     (Supersede, new { id, r = current, t = "The kettle is green.", s = cs.Scope })
                 })
        {
            var body = await h.QueryAsync(query, vars);
            Assert.Equal("CONFLICT", Code(body));
            var extensions = body!["errors"]![0]!["extensions"]!;
            Assert.Equal((next.DisplayId, "superseded"),
                (extensions["successor"]!.GetValue<string>(), extensions["closedOut"]!.GetValue<string>()));
        }

        Assert.Equal(rows, LogRows(h));
        Assert.Equal("The kettle is new.", (await FactAsync(h, next.Id)).Text);
    }

    [Fact]
    public async Task Retire_RetiredFact_ConflictSaysRetired()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = await AddAsync(h, cs.Key, "The kettle is old.");
        var (id, revision) = await NodeAsync(h, fact.DisplayId, cs.Scope);
        NoErrors(await h.QueryAsync(Retire, new { id, r = revision, s = cs.Scope }));
        var current = (await FactAsync(h, fact.Id)).Revision;

        var body = await h.QueryAsync(Retire, new { id, r = current, s = cs.Scope });

        Assert.Equal("CONFLICT", Code(body));
        Assert.Equal("retired", body!["errors"]![0]!["extensions"]!["closedOut"]!.GetValue<string>());
        Assert.Null(body["errors"]![0]!["extensions"]!["successor"]);
    }

    [Fact]
    public async Task Conflict_SuccessorOutOfScope_LeftOut()
    {
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions { Args = [WorkTerm] });
        var org = (await h.Services.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => o.Name == "Personal")
            .Id;
        var fact = await MemoryOf(h)
            .AddFactAsync(new NewFact(org, null, FactType.User, "The owner deploys on Fridays."), ChangeContext.Owner,
                Ct);
        var personal = new { };
        var (id, revision) = await NodeAsync(h, fact.DisplayId, personal);
        // the agent's wording names a work term: its successor is the work organisation's
        var next = await Actions(h).UpdateFactAsync(new FactRef(fact.Id),
            new FactPatch("The owner deploys Contoso on Fridays."), fact.Revision, null, Agent, Ct);
        Assert.NotEqual(org, next.OrgId);

        var body = await h.QueryAsync(Update, new { id, r = revision, p = new { kind = "rule" }, s = personal });

        Assert.Equal("CONFLICT", Code(body));
        Assert.Null(body!["errors"]![0]!["extensions"]!["successor"]);
        Assert.DoesNotContain(next.DisplayId, body.ToJsonString(), StringComparison.Ordinal);
    }
}
