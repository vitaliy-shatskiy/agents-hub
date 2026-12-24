using AgentsHub.Memory;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactMutationKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The site's fact writes over GraphQL: the site session's provenance, revision-checked and scoped, the shadow phase
///     and the work view's personal facts read-only.
/// </summary>
public sealed class GraphqlFactMutationTests(SharedMemoryHub shared) : IClassFixture<SharedMemoryHub>
{
    [Fact]
    public async Task Update_StaleRevision_Conflict_NothingWritten()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = await AddAsync(h, cs.Key, "The kettle is old.");
        var (id, revision) = await NodeAsync(h, fact.DisplayId, cs.Scope);
        await MemoryOf(h).MarkStaleAsync([fact.Id], "changed", Agent, Ct);
        var rows = LogRows(h);

        var body = await h.QueryAsync(Update, new { id, r = revision, p = new { kind = "rule" }, s = cs.Scope });

        Assert.Equal("CONFLICT", Code(body));
        Assert.Equal(revision + 1, body!["errors"]![0]!["extensions"]!["revision"]!.GetValue<long>());
        Assert.Equal(rows, LogRows(h));
        Assert.Null((await FactAsync(h, fact.Id)).Kind);
    }

    [Fact]
    public async Task Update_RewordedByAgent_ConflictNamesSuccessor()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = await AddAsync(h, cs.Key, "The kettle is old.");
        var (id, revision) = await NodeAsync(h, fact.DisplayId, cs.Scope);
        // an agent's rewording, on the pipe's path
        var next = await Actions(h).UpdateFactAsync(new FactRef(fact.Id), new FactPatch("The kettle is new."),
            fact.Revision, null, Agent, Ct);

        var body = await h.QueryAsync(Update,
            new { id, r = revision, p = new { text = "The kettle is blue." }, s = cs.Scope });

        Assert.Equal("CONFLICT", Code(body));
        Assert.Equal(next.DisplayId, body!["errors"]![0]!["extensions"]!["successor"]!.GetValue<string>());
        Assert.Equal("The kettle is new.", (await FactAsync(h, next.Id)).Text);
    }

    [Fact]
    public async Task Update_NewText_Supersedes_ReturnsBoth()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = await AddAsync(h, cs.Key, "The kettle is old.");
        var (id, revision) = await NodeAsync(h, fact.DisplayId, cs.Scope);

        var body = await h.QueryAsync(Update,
            new { id, r = revision, p = new { text = "The kettle is new." }, s = cs.Scope });

        NoErrors(body);
        var write = body!["data"]!["updateFact"]!;
        Assert.Equal("The kettle is new.", write["fact"]!["text"]!.GetValue<string>());
        Assert.NotEqual(fact.DisplayId, write["fact"]!["displayId"]!.GetValue<string>());
        Assert.Equal(fact.DisplayId, write["superseded"]!["displayId"]!.GetValue<string>());
        Assert.NotNull(write["superseded"]!["validTo"]);

        // the same wording again through supersedeFact changes nothing
        var (newId, newRevision) = await NodeAsync(h, write["fact"]!["displayId"]!.GetValue<string>(), cs.Scope);
        var same = await h.QueryAsync(Supersede,
            new { id = newId, r = newRevision, t = "The kettle is new.", s = cs.Scope });
        Assert.Equal("REFUSED", Code(same));
        Assert.Equal("nothing changes: the text is the same", Message(same));
        var reworded = await h.QueryAsync(Supersede,
            new { id = newId, r = newRevision, t = "The kettle is red.", s = cs.Scope });
        NoErrors(reworded);
        Assert.Equal("The kettle is red.", reworded!["data"]!["supersedeFact"]!["fact"]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Update_FlippedCard_FileRewritten()
    {
        await using var h = await MemoryHub.StartAsync(KettleCard());
        await FlipPersonalAsync(h);
        var fact = await KettleFactAsync(h);
        var (id, revision) = await NodeAsync(h, fact.DisplayId, Cs);

        var body = await h.QueryAsync(Update,
            new { id, r = revision, p = new { text = "The kettle is on the shelf." }, s = Cs });

        NoErrors(body);
        var text = await File.ReadAllTextAsync(KettlePath(h), Ct);
        Assert.Contains("The kettle is on the shelf.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("in the kitchen", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Provenance_IsOwnerAndSiteSession()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = await AddAsync(h, cs.Key, "The kettle is old.");
        var (id, revision) = await NodeAsync(h, fact.DisplayId, cs.Scope);

        NoErrors(await h.QueryAsync(Update, new { id, r = revision, p = new { kind = "rule" }, s = cs.Scope }));

        var history = await h.QueryAsync(
            "query($d: String!) { fact(displayId: $d, scope: { project: \"" + cs.Key +
            "\" }) { history(first: 1) { edges { node { by { agent session } } } } } }",
            new { d = fact.DisplayId });
        var by = history!["data"]!["fact"]!["history"]!["edges"]![0]!["node"]!["by"]!;
        Assert.Equal("owner", by["agent"]!.GetValue<string>());
        Assert.StartsWith("site:", by["session"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.NotEqual("site:signin", by["session"]!.GetValue<string>());
    }

    [Fact]
    public async Task FileOwned_EditRefused_VerifyAllowed()
    {
        await using var h = await MemoryHub.StartAsync(KettleCard());
        var fact = await KettleFactAsync(h);
        await MemoryOf(h).MarkStaleAsync([fact.Id], "changed", Agent, Ct);
        var (id, revision) = await NodeAsync(h, fact.DisplayId, Cs);
        var rows = LogRows(h);

        foreach (var (query, vars) in new (string, object)[]
                 {
                     (Update, new { id, r = revision, p = new { text = "The kettle is gone." }, s = Cs }),
                     (Supersede, new { id, r = revision, t = "The kettle is gone.", s = Cs }),
                     (Retire, new { id, r = revision, s = Cs })
                 })
        {
            var body = await h.QueryAsync(query, vars);
            Assert.Equal("REFUSED", Code(body));
            Assert.Contains("is still in the shadow phase", Message(body), StringComparison.Ordinal);
        }

        Assert.Equal(rows, LogRows(h));

        var verified = await h.QueryAsync("mutation($id: ID!) { markFactVerified(id: $id) { verifiedAt freshness } }",
            new { id });
        NoErrors(verified);
        Assert.NotNull(verified!["data"]!["markFactVerified"]!["verifiedAt"]);
    }

    [Fact]
    public async Task PersonalFromWorkProject_Refused()
    {
        // a work project shows the personal feedback card to be read only
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Cards = new Dictionary<string, IReadOnlyList<(string, string)>>
            {
                ["personal"] =
                [
                    ("answers.md",
                        "---\nname: answers\ndescription: How to answer\nmetadata:\n  type: feedback\n---\n\nKeep answers short.\n")
                ]
            }
        });
        var feedback = await FactAsync(h,
            await h.Services.GetRequiredService<HubReader>().ReadAsync<MemoryDbContext, long>(
                (db, c) => db.Facts.Where(f => f.Text == "Keep answers short.").Select(f => f.Id).SingleAsync(c), Ct));
        var work = new { project = "WK" };
        var (id, revision) = await NodeAsync(h, feedback.DisplayId, work);

        var rows = LogRows(h);

        foreach (var (query, vars) in new (string, object)[]
                 {
                     (Update, new { id, r = revision, p = new { kind = "rule" }, s = work }),
                     (Supersede, new { id, r = revision, t = "Keep answers very short.", s = work }),
                     (Retire, new { id, r = revision, s = work })
                 })
        {
            var body = await h.QueryAsync(query, vars);
            Assert.Equal("REFUSED", Code(body));
            Assert.Equal(
                $"{feedback.DisplayId} is a personal fact and WK is a work project: it is read-only here; change it from a personal project",
                Message(body));
        }

        Assert.Equal(rows, LogRows(h));
        Assert.Null((await FactAsync(h, feedback.Id)).Kind);
    }

    [Fact]
    public async Task TextMutation_WithoutScope_RejectedBySchema()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = await AddAsync(h, cs.Key, "The kettle is old.");
        var (id, revision) = await NodeAsync(h, fact.DisplayId, cs.Scope);
        var rows = LogRows(h);

        var body = await h.QueryAsync(
            "mutation($id: ID!, $r: Long!) { updateFact(id: $id, revision: $r, patch: { kind: \"rule\" }) { fact { kind } } }",
            new { id, r = revision });

        // a document validation error names the missing argument: the resolver never ran
        Assert.Null(body!["data"]);
        var error = body["errors"]![0]!;
        Assert.Equal(("updateFact", "scope"),
            (error["extensions"]!["field"]!.GetValue<string>(), error["extensions"]!["argument"]!.GetValue<string>()));
        Assert.EndsWith("#sec-Required-Arguments", error["extensions"]!["specifiedBy"]!.GetValue<string>(),
            StringComparison.Ordinal);
        Assert.Null(error["path"]);
        Assert.Equal(rows, LogRows(h));
    }
}
