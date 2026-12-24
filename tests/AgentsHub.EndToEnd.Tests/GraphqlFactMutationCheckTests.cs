using System.Text.Json;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactMutationKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A card read in through the site, a fact's check run, verified and retired.</summary>
public sealed class GraphqlFactMutationCheckTests(SharedMemoryHub shared) : IClassFixture<SharedMemoryHub>
{
    [Fact]
    public async Task ReadCardFile_OtherScope_NotFound()
    {
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Cards = new Dictionary<string, IReadOnlyList<(string, string)>>
            {
                ["work"] = [("rollout.md", Kettle.Replace("kettle", "rollout", StringComparison.Ordinal))]
            }
        });
        var list = await h.QueryAsync("query { memoryCards(scope: { project: \"WK\" }) { items { id slug } } }");
        var card = list!["data"]!["memoryCards"]!["items"]!.AsArray()
            .Single(c => c!["slug"]!.GetValue<string>() == "rollout")!["id"]!.GetValue<string>();
        var rows = LogRows(h);

        var body = await h.QueryAsync(ReadCard, new { c = card });

        Assert.Equal("NOT_FOUND", Code(body));
        Assert.Equal(rows, LogRows(h));
    }

    [Fact]
    public async Task RunCheck_FileOwnedFact_Allowed()
    {
        await using var h = await MemoryHub.StartAsync(KettleCard());
        var fact = await KettleFactAsync(h);
        var file = KettlePath(h);
        // a shadow-phase card takes no check through the hub: the row is seeded as an import could hold it
        await h.Services.GetRequiredService<HubWriter>().WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            var row = await db.Facts.SingleAsync(f => f.Id == fact.Id, c);
            (row.CheckId, row.CheckArgs) = ("file-exists", JsonSerializer.Serialize(new { path = file }));
            return await db.SaveChangesAsync(c);
        }, Ct);
        var (id, _) = await NodeAsync(h, fact.DisplayId, Cs);

        var body = await h.QueryAsync("mutation($id: ID!) { runFactCheck(id: $id) { holds fact { owner movedOut } } }",
            new { id });

        NoErrors(body);
        Assert.True(body!["data"]!["runFactCheck"]!["holds"]!.GetValue<bool>());
        // the write names no scope, so its answer is bare: the owner is read again in the view's scope
        Assert.True(body["data"]!["runFactCheck"]!["fact"]!["movedOut"]!.GetValue<bool>());
        Assert.Equal("NONE", body["data"]!["runFactCheck"]!["fact"]!["owner"]!.GetValue<string>());
        var owner = await h.QueryAsync(
            "query($d: String!) { fact(displayId: $d, scope: { project: \"DM\" }) { owner } }",
            new { d = fact.DisplayId });
        Assert.Equal("FILE", owner!["data"]!["fact"]!["owner"]!.GetValue<string>());
    }

    [Fact]
    public async Task TextMutation_OtherOrganisationsFact_NotFound_NothingWritten()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var wk = await shared.ProjectAsync(DataClass.Work);
        var work = await AddAsync(h, wk.Key, "The rollout goes region by region.");
        var (id, revision) = await NodeAsync(h, work.DisplayId, new { project = wk.Key });
        var rows = LogRows(h);

        foreach (var (query, vars) in new (string, object)[]
                 {
                     (Update, new { id, r = revision, p = new { kind = "rule" }, s = cs.Scope }),
                     (Supersede, new { id, r = revision, t = "The rollout is done.", s = new { } }),
                     (Retire, new { id, r = revision, s = new { org = cs.Org } })
                 })
        {
            var body = await h.QueryAsync(query, vars);
            Assert.Equal("NOT_FOUND", Code(body));
            Assert.DoesNotContain("rollout", body!.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(rows, LogRows(h));
        Assert.Null((await FactAsync(h, work.Id)).ValidTo);
    }

    [Fact]
    public async Task MarkVerified_ClearsStale()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = await AddAsync(h, cs.Key, "The kettle is old.");
        await MemoryOf(h).MarkStaleAsync([fact.Id], "changed", Agent, Ct);
        var (id, _) = await NodeAsync(h, fact.DisplayId, cs.Scope);

        var body = await h.QueryAsync(
            "mutation($id: ID!) { markFactVerified(id: $id) { freshness staleReasons verifiedAt } }", new { id });

        NoErrors(body);
        Assert.Equal("FRESH", body!["data"]!["markFactVerified"]!["freshness"]!.GetValue<string>());
        Assert.Empty(body["data"]!["markFactVerified"]!["staleReasons"]!.AsArray());
        Assert.False((await FactAsync(h, fact.Id)).IsStale);
    }

    [Fact]
    public async Task RunCheck_NoCheck_Refused_Holds_Fails()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var file = Path.Combine(h.Root("personal-repo"),
            $"{cs.Key}-kettle.txt"); // a check reads only under the configured roots
        await File.WriteAllTextAsync(file, "kettle", Ct);
        var plain = await AddAsync(h, cs.Key, "The kettle is old.");
        var checkedFact = await AddAsync(h, cs.Key, "The kettle notes exist.", "file-exists",
            JsonSerializer.Serialize(new { path = file }));
        const string Run = "mutation($id: ID!) { runFactCheck(id: $id) { holds detail fact { freshness } } }";

        Assert.Equal("REFUSED",
            Code(await h.QueryAsync(Run, new { id = (await NodeAsync(h, plain.DisplayId, cs.Scope)).Id })));
        var (id, _) = await NodeAsync(h, checkedFact.DisplayId, cs.Scope);
        var holds = (await h.QueryAsync(Run, new { id }))!["data"]!["runFactCheck"]!;
        Assert.True(holds["holds"]!.GetValue<bool>());
        Assert.Equal("FRESH", holds["fact"]!["freshness"]!.GetValue<string>());
        File.Delete(file);
        var fails = (await h.QueryAsync(Run, new { id }))!["data"]!["runFactCheck"]!;
        Assert.False(fails["holds"]!.GetValue<bool>());
        Assert.False(string.IsNullOrEmpty(fails["detail"]!.GetValue<string>()));
        Assert.Equal("CHECK", fails["fact"]!["freshness"]!.GetValue<string>());
    }

    [Fact]
    public async Task Retire_NamesCardsLeft_StaleRevisionConflict()
    {
        await using var h = await MemoryHub.StartAsync(KettleCard());
        await FlipPersonalAsync(h);
        var fact = await KettleFactAsync(h);
        var (id, revision) = await NodeAsync(h, fact.DisplayId, Cs);

        Assert.Equal("CONFLICT", Code(await h.QueryAsync(Retire, new { id, r = revision - 1, s = Cs })));
        Assert.Null((await FactAsync(h, fact.Id)).ValidTo);
        var body = await h.QueryAsync(Retire, new { id, r = revision, s = Cs });

        NoErrors(body);
        var retired = body!["data"]!["retireFact"]!;
        Assert.Equal("RETIRED", retired["fact"]!["freshness"]!.GetValue<string>());
        Assert.Equal("gone", retired["fact"]!["retireReason"]!.GetValue<string>());
        Assert.Equal(fact.Cards, retired["leftCards"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.DoesNotContain("in the kitchen", await File.ReadAllTextAsync(KettlePath(h), Ct),
            StringComparison.Ordinal);
    }

    // a write in a request must drop what the request read of organisations and projects: they are read once before the
    // write and once after it
    [Fact]
    public async Task Retire_ScopeLoadedAfterTheWrite_ReadsOrgsAndProjectsAgain()
    {
        CountingProxy<IUbtService>? calls = null;
        await using var h = await MemoryHub.StartAsync(KettleCard(new MemoryHubOptions
        { Configure = b => calls = CountingProxy.Replace<IUbtService>(b.Services) }));
        await FlipPersonalAsync(h);
        var fact = await KettleFactAsync(h);
        var (id, revision) = await NodeAsync(h, fact.DisplayId, Cs);
        calls!.Reset();

        var body = await h.QueryAsync(Retire, new { id, r = revision, s = Cs });

        NoErrors(body);
        // 4 reads through the whole retire; 3 would mean the answer's scope reused the list read before the write
        Assert.Equal(4, calls["ProjectsAsync"]);
    }

    [Fact]
    public async Task Retire_AfterCheckRunBumpedRevision_Conflict()
    {
        await using var h = await MemoryHub.StartAsync();
        var file = Path.Combine(h.Root("personal-repo"), "kettle.txt");
        await File.WriteAllTextAsync(file, "kettle", Ct);
        var fact = await AddAsync(h, "DM", "The kettle notes exist.", "file-exists",
            JsonSerializer.Serialize(new { path = file }));
        var (id, revision) = await NodeAsync(h, fact.DisplayId, Cs);
        h.Hub.Time.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(new CheckRunCounts(1, 0),
            await h.Services.GetRequiredService<IFactChecks>().RunDueAsync(TimeSpan.Zero, ChangeContext.Hub, Ct));
        var body = await h.QueryAsync(Retire, new { id, r = revision, s = Cs });

        Assert.Equal("CONFLICT", Code(body));
        Assert.Null((await FactAsync(h, fact.Id)).ValidTo);
    }
}
