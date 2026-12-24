using System.Buffers.Text;
using System.Security.Cryptography;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The site's memory reads over GraphQL.</summary>
public sealed class GraphqlFactTests(SharedMemoryHub shared) : IClassFixture<SharedMemoryHub>
{
    [Fact]
    public async Task Facts_StaleFirst()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var facts = await AddAsync(h, cs.Key, 10);
        await MemoryOf(h).MarkStaleAsync([facts[1].Id, facts[4].Id, facts[7].Id], "a cited file changed",
            ChangeContext.Owner, Ct);

        var edges = Edges(await FactsAsync(h, new { scope = new { project = cs.Key } }));

        Assert.Equal(10, edges.Count);
        Assert.All(edges.Take(3), e => Assert.Equal("CHECK", e!["node"]!["freshness"]!.GetValue<string>()));
        Assert.All(edges.Take(3), e => Assert.True(e!["orderKey"]!["stale"]!.GetValue<bool>()));
        Assert.Equal(["a cited file changed"],
            edges[0]!["node"]!["staleReasons"]!.AsArray().Select(r => r!.GetValue<string>()));
        Assert.Equal([facts[7].DisplayId, facts[4].DisplayId, facts[1].DisplayId],
            edges.Take(3).Select(e => e!["node"]!["displayId"]!.GetValue<string>()));
        Assert.All(edges.Skip(3), e => Assert.Equal("FRESH", e!["node"]!["freshness"]!.GetValue<string>()));
        Assert.All(edges, e => Assert.Equal("OWN", e!["group"]!.GetValue<string>()));
    }

    [Fact]
    public async Task FactCounts_EqualConnectionTotal()
    {
        await using var h = await MemoryHub.StartAsync("bom.md");
        var own = await AddAsync(h, "DM", 4);
        await AddAsync(h, "WK", 3, "work fact");
        await MemoryOf(h)
            .AddFactAsync(
                new NewFact(await OrgAsync(h, "Personal"), null, FactType.User, "A personal fact of no card."),
                ChangeContext.Owner, Ct);
        await MemoryOf(h).MarkStaleAsync([own[0].Id], "changed", ChangeContext.Owner, Ct);
        object[] filters =
        [
            new { scope = new { project = "DM" } },
            new { scope = new { project = "DM" }, staleOnly = true },
            new { scope = new { } },
            new { scope = new { project = "WK" } },
            new { scope = new { project = "WK" }, personal = false },
            new { scope = new { org = "Acme" } }
        ];
        foreach (var filter in filters)
        {
            var body = await h.QueryAsync(
                "query($f: FactFilterInput!) { factCounts(filter: $f) { total byGroup { group count } stale } "
                + "facts(filter: $f) { totalCount edges { cursor } } }", new { f = filter });
            NoErrors(body);
            var counts = body!["data"]!["factCounts"]!;
            var total = counts["total"]!.GetValue<int>();
            Assert.Equal(total, body["data"]!["facts"]!["totalCount"]!.GetValue<int>());
            Assert.Equal(total, Edges(body["data"]!["facts"]!).Count);
            Assert.Equal(total, counts["byGroup"]!.AsArray().Sum(g => g!["count"]!.GetValue<int>()));
            Assert.Equal(4, counts["byGroup"]!.AsArray().Count);
        }
    }

    [Fact]
    public async Task Facts_Paged_NoDuplicates_BadCursorRefused()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var facts = await AddAsync(h, cs.Key, 25);
        await MemoryOf(h).MarkStaleAsync([facts[3].Id, facts[20].Id], "changed", ChangeContext.Owner, Ct);
        var seen = new List<string>();
        string? after = null;
        for (var page = 0; page < 5; page++)
        {
            var connection = await FactsAsync(h, new { scope = new { project = cs.Key } }, first: 10, after: after);
            seen.AddRange(Edges(connection).Select(e => e!["node"]!["displayId"]!.GetValue<string>()));
            if (!connection["pageInfo"]!["hasNextPage"]!.GetValue<bool>())
                break;
            after = connection["pageInfo"]!["endCursor"]!.GetValue<string>();
        }

        Assert.Equal(25, seen.Count);
        Assert.Equal(25, seen.Distinct().Count());

        foreach (var bad in new[] { "garbage", Base64Url.EncodeToString("t:{}"u8), Base64Url.EncodeToString("fh:5"u8) })
        {
            var refused = await h.QueryAsync(FactsQuery,
                Vars(("f", new { scope = new { project = cs.Key } }), ("a", bad)));
            Assert.Equal("BAD_CURSOR", Code(refused));
        }

        // a history cursor is no facts cursor
        var history = await h.QueryAsync(
            "query($d: String!) { fact(displayId: $d, scope: { project: \"" + cs.Key +
            "\" }) { history(first: 1) { edges { cursor } } } }",
            new { d = facts[0].DisplayId });
        var historyCursor = history!["data"]!["fact"]!["history"]!["edges"]![0]!["cursor"]!.GetValue<string>();
        Assert.Equal("BAD_CURSOR",
            Code(await h.QueryAsync(FactsQuery,
                Vars(("f", new { scope = new { project = cs.Key } }), ("a", historyCursor)))));

        await AddAsync(h, cs.Key, 100, "more");
        Assert.Equal(100, Edges(await FactsAsync(h, new { scope = new { project = cs.Key } }, first: 500)).Count);
    }

    [Fact]
    public async Task Scope_ProjectAndOrg_Refused()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();

        var body = await h.QueryAsync(FactsQuery, Vars(("f", new { scope = new { project = cs.Key, org = cs.Org } })));

        Assert.Equal("REFUSED", Code(body));
        Assert.Equal("name a project or an organisation, not both", Message(body));
        // the pipe's order and sentences: the organisation is looked up first, an empty name names nothing
        var nobody = await h.QueryAsync(FactsQuery,
            Vars(("f", new { scope = new { project = cs.Key, org = "Nobody" } })));
        Assert.Equal(("NOT_FOUND", "organisation Nobody does not exist"), (Code(nobody), Message(nobody)));
        var none = await h.QueryAsync(FactsQuery, Vars(("f", new { scope = new { project = "ZZ" } })));
        Assert.Equal(("NOT_FOUND", "project ZZ does not exist"), (Code(none), Message(none)));
        NoErrors(await h.QueryAsync(FactsQuery, Vars(("f", new { scope = new { project = cs.Key, org = "" } }))));
    }

    [Fact]
    public async Task FactConflict_OtherSideOutOfScope_TextNulled()
    {
        await using var h = await MemoryHub.StartAsync("bom.md");
        var mine = (await AddAsync(h, "DM", 1, "a personal fact"))[0];
        var work = (await AddAsync(h, "WK", 1, "a work fact"))[0];
        await SeedConflictAsync(h, work.OrgId, await CardRowAsync(h, "with-bom"), work.Id, mine.Id,
            "the rollout wording", "the personal wording");
        const string Fields = "hubText fileText hubFact { displayId } fileFact { displayId }";

        var body = await h.QueryAsync(
            "query($d: String!) { fact(displayId: $d, scope: { project: \"DM\" }) { conflict { " + Fields + " } } "
            + "memoryConflicts(scope: { project: \"DM\" }) { " + Fields + " } }", new { d = mine.DisplayId });

        NoErrors(body);
        foreach (var conflict in new[] { body!["data"]!["fact"]!["conflict"]!, body["data"]!["memoryConflicts"]![0]! })
        {
            Assert.Null(conflict["hubText"]);
            Assert.Null(conflict["hubFact"]);
            Assert.Equal("the personal wording", conflict["fileText"]!.GetValue<string>());
            Assert.Equal(mine.DisplayId, conflict["fileFact"]!["displayId"]!.GetValue<string>());
        }

        Assert.DoesNotContain("rollout", body.ToJsonString(), StringComparison.Ordinal);
    }

    // a conflict on a card the scope does not see is not listed: its non-null card would throw and null the whole list
    [Fact]
    public async Task MemoryConflicts_CardOutOfScope_LeftOut_NoError()
    {
        await using var h = await MemoryHub.StartAsync("bom.md", "work/plain-lf.md");
        var personal = await OrgAsync(h, "Personal");
        var dropped = await MemoryOf(h)
            .AddFactAsync(new NewFact(personal, null, FactType.User, "A personal fact the work card dropped."),
                ChangeContext.Owner, Ct);
        await MemoryOf(h).RetireFactAsync(new FactRef(dropped.Id), "the file dropped it", ChangeContext.Owner, Ct);
        // a live fact the card shows (the loader's no-read path) and a live fact of no card (the card read in the scope)
        var keptNode = Edges(await FactsAsync(h, new { scope = new { } })).Single(e =>
            e!["node"]!["text"]!.GetValue<string>() == "The file starts with a BOM.")!["node"]!;
        var kept = (Id: keptNode["rowId"]!.GetValue<long>(), DisplayId: keptNode["displayId"]!.GetValue<string>());
        var loose = await MemoryOf(h)
            .AddFactAsync(new NewFact(personal, null, FactType.User, "A personal fact of no card."),
                ChangeContext.Owner, Ct);
        await SeedConflictAsync(h, await OrgAsync(h, "Acme"), await CardRowAsync(h, "kettle-descaling"), dropped.Id,
            null);
        await SeedConflictAsync(h, personal, await CardRowAsync(h, "with-bom"), kept.Id, null);
        await SeedConflictAsync(h, personal, await CardRowAsync(h, "with-bom"), null, loose.Id);

        var body = await h.QueryAsync(
            "query($a: String!, $b: String!, $c: String!) { memoryConflicts(scope: { }) { card { slug } hubFact { displayId } "
            + "fileFact { displayId } } dropped: fact(displayId: $a, scope: { }) { conflict { card { slug } } } "
            + "kept: fact(displayId: $b, scope: { }) { cards { slug } conflict { card { slug } } } loose: fact(displayId: $c, scope: { }) { conflict { card { slug } } } }",
            new { a = dropped.DisplayId, b = kept.DisplayId, c = loose.DisplayId });

        NoErrors(body);
        var listed = body!["data"]!["memoryConflicts"]!.AsArray();
        Assert.Equal([loose.DisplayId, kept.DisplayId],
            listed.Select(k => (k!["fileFact"] ?? k["hubFact"])!["displayId"]!.GetValue<string>()));
        Assert.All(listed, k => Assert.Equal("with-bom", k!["card"]!["slug"]!.GetValue<string>()));
        Assert.Null(body["data"]!["dropped"]!["conflict"]);
        Assert.Equal("with-bom",
            Assert.Single(body["data"]!["kept"]!["cards"]!.AsArray())!["slug"]!.GetValue<string>());
        Assert.Equal("with-bom", body["data"]!["kept"]!["conflict"]!["card"]!["slug"]!.GetValue<string>());
        Assert.Equal("with-bom", body["data"]!["loose"]!["conflict"]!["card"]!["slug"]!.GetValue<string>());
        Assert.DoesNotContain("kettle", body.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FactConflicts_CardTheProjectDoesNotSee_NotCounted()
    {
        await using var h = await MemoryHub.StartAsync("plain-lf.md", "work/why-how.md");
        var dropped = (await AddAsync(h, "WK", 1, "a work fact a personal card dropped"))[0];
        var other = (await AddAsync(h, "WK", 1, "a work fact of a work card"))[0];
        var acme = await OrgAsync(h, "Acme");
        // kettle-descaling is a personal reference card of DM: none of its live facts is seen in WK
        await SeedConflictAsync(h, acme, await CardRowAsync(h, "kettle-descaling"), dropped.Id, null);
        await SeedConflictAsync(h, acme, await CardRowAsync(h, "commit-style"), other.Id, null);

        var body = await h.QueryAsync(
            "query($d: String!) { factCounts(filter: { scope: { project: \"WK\" } }) { conflicts } "
            + "facts(filter: { scope: { project: \"WK\" }, conflictsOnly: true }) { totalCount edges { node { displayId } } } "
            + "fact(displayId: $d, scope: { project: \"WK\" }) { displayId conflict { notice } } "
            + "memoryConflicts(scope: { project: \"WK\" }) { card { slug } } }", new { d = dropped.DisplayId });

        NoErrors(body);
        Assert.Equal(1, body!["data"]!["factCounts"]!["conflicts"]!.GetValue<int>());
        Assert.Equal(1, body["data"]!["facts"]!["totalCount"]!.GetValue<int>());
        Assert.Equal([other.DisplayId],
            Edges(body["data"]!["facts"]!).Select(e => e!["node"]!["displayId"]!.GetValue<string>()));
        Assert.Equal(dropped.DisplayId, body["data"]!["fact"]!["displayId"]!.GetValue<string>());
        Assert.Null(body["data"]!["fact"]!["conflict"]);
        Assert.Equal("commit-style",
            Assert.Single(body["data"]!["memoryConflicts"]!.AsArray())!["card"]!["slug"]!.GetValue<string>());
    }

    [Fact]
    public async Task FactCards_ArchivedFact_OnlyCardsTheScopeSees()
    {
        await using var h = await MemoryHub.StartAsync("plain-lf.md", "work/why-how.md");
        var acme = await OrgAsync(h, "Acme");
        var archived = await MemoryOf(h)
            .AddFactAsync(new NewFact(acme, null, FactType.Reference, "An archived work fact."), ChangeContext.Owner,
                Ct);
        await MemoryOf(h).RetireFactAsync(new FactRef(archived.Id), "archived", ChangeContext.Owner, Ct);
        var (work, personal, personalOrg) = (await CardRowAsync(h, "commit-style"),
            await CardRowAsync(h, "kettle-descaling"), await OrgAsync(h, "Personal"));
        await h.Services.GetRequiredService<HubWriter>().WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            db.CardFacts.Add(new CardFact { CardId = work, FactId = archived.Id, OrgId = acme, Ordinal = 50 });
            db.CardFacts.Add(
                new CardFact { CardId = personal, FactId = archived.Id, OrgId = personalOrg, Ordinal = 50 });
            return await db.SaveChangesAsync(c);
        }, Ct);

        var body = await h.QueryAsync(
            "query($d: String!) { fact(displayId: $d, scope: { project: \"WK\" }) { freshness cards { slug realPath } "
            + "cardCount owner fileOwnedPath } }", new { d = archived.DisplayId });

        NoErrors(body);
        var fact = body!["data"]!["fact"]!;
        Assert.Equal("RETIRED", fact["freshness"]!.GetValue<string>());
        Assert.Equal("commit-style", Assert.Single(fact["cards"]!.AsArray())!["slug"]!.GetValue<string>());
        Assert.Equal(1, fact["cardCount"]!.GetValue<int>());
        Assert.Equal("FILE", fact["owner"]!.GetValue<string>());
        Assert.EndsWith("why-how.md", fact["fileOwnedPath"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.DoesNotContain("kettle", body.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain("plain-lf", body.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FactCards_AreCardsTheScopeSees()
    {
        await using var h = await MemoryHub.StartAsync("bom.md", "why-how.md", "work/plain-lf.md");
        foreach (var scope in new object[]
                     { new { project = "DM" }, new { project = "WK" }, new { }, new { org = "Acme" } })
        {
            var body = await h.QueryAsync(
                "query($s: FactScopeInput!) { facts(filter: { scope: $s, includeRetired: true }) { edges { node { cards { id } } } } "
                + "memoryCards(scope: $s) { items { id } } }", new { s = scope });
            NoErrors(body);
            var tree = body!["data"]!["memoryCards"]!["items"]!.AsArray().Select(c => c!["id"]!.GetValue<string>())
                .ToHashSet();
            var named = Edges(body["data"]!["facts"]!).SelectMany(e => e!["node"]!["cards"]!.AsArray())
                .Select(c => c!["id"]!.GetValue<string>()).ToList();
            Assert.NotEmpty(named);
            Assert.All(named, id => Assert.Contains(id, tree));
        }
    }

    [Fact]
    public async Task Fact_OtherScope_Null()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var wk = await shared.ProjectAsync(DataClass.Work);
        var work = (await AddAsync(h, wk.Key, 1, "The rollout goes region by region"))[0];
        const string Query =
            "query($d: String!, $s: FactScopeInput!) { fact(displayId: $d, scope: $s) { displayId text orgName } }";

        foreach (var scope in new object[] { new { }, new { project = cs.Key }, new { org = cs.Org } })
        {
            var body = await h.QueryAsync(Query, new { d = work.DisplayId, s = scope });
            NoErrors(body);
            Assert.Null(body!["data"]!["fact"]);
            Assert.DoesNotContain("rollout", body.ToJsonString(), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(wk.Org, body.ToJsonString(), StringComparison.Ordinal);
        }

        var seen = await h.QueryAsync(Query, new { d = work.DisplayId, s = new { project = wk.Key } });
        Assert.Equal(wk.Org, seen!["data"]!["fact"]!["orgName"]!.GetValue<string>());
        // the shared hub's fact ids grow across the class: an id past its newest fact is one that does not exist
        var absent = $"F-{h.Hub.Scalar("SELECT coalesce(max(Id), 0) FROM mem_Fact") + 1}";
        Assert.Null((await h.QueryAsync(Query, new { d = absent, s = new { } }))!["data"]!["fact"]);
    }

    [Fact]
    public async Task PersonalUserFeedback_ShownInWorkProject_ReadOnly()
    {
        await using var h = await MemoryHub.StartAsync("bom.md");

        var edges = Edges(await FactsAsync(h, new { scope = new { project = "WK" } }));

        var personal = Assert.Single(edges,
            e => e!["node"]!["text"]!.GetValue<string>() == "The file starts with a BOM.");
        Assert.Equal("PERSONAL", personal!["group"]!.GetValue<string>());
        Assert.Equal("USER", personal["node"]!["type"]!.GetValue<string>());
        Assert.Equal("FILE",
            personal["node"]!["owner"]!.GetValue<string>()); // imported: the directory is in the shadow phase
        Assert.Empty(Edges(await FactsAsync(h, new { scope = new { project = "WK" }, personal = false })));
    }

    [Fact]
    public async Task PersonalWithoutCard_NotShownInWorkProject()
    {
        // its own hub: the unscoped list it reads pages through every fact the hub holds
        await using var h = await MemoryHub.StartAsync();
        var loose = await MemoryOf(h).AddFactAsync(
            new NewFact(await OrgAsync(h, "Personal"), null, FactType.User, "The owner prefers short answers."),
            ChangeContext.Owner, Ct);

        Assert.DoesNotContain(Edges(await FactsAsync(h, new { scope = new { project = "WK" } })),
            e => e!["node"]!["displayId"]!.GetValue<string>() == loose.DisplayId);
        var everywhere = Assert.Single(Edges(await FactsAsync(h, new { scope = new { } })),
            e => e!["node"]!["displayId"]!.GetValue<string>() == loose.DisplayId);
        Assert.Equal("EVERYWHERE", everywhere!["group"]!.GetValue<string>());
    }

    [Fact]
    public async Task CardFile_ByteIdenticalToDisk()
    {
        await using var h = await MemoryHub.StartAsync("bom.md");
        var id = await CardIdAsync(h, new { project = "DM" }, "with-bom");

        var body = await h.QueryAsync(
            "query($c: ID!) { cardFile(card: $c, scope: { project: \"DM\" }) { bytesBase64 sha256 size hasBom equal "
            + "tooLarge missing card { slug } spans { firstLine lastLine fact { displayId } } } }", new { c = id });

        NoErrors(body);
        var file = body!["data"]!["cardFile"]!;
        var disk = await File.ReadAllBytesAsync(Path.Combine(h.Root("personal"), "bom.md"), Ct);
        Assert.Equal(disk, Convert.FromBase64String(file["bytesBase64"]!.GetValue<string>()));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(disk)), file["sha256"]!.GetValue<string>());
        Assert.Equal(disk.Length, file["size"]!.GetValue<long>());
        Assert.True(file["hasBom"]!.GetValue<bool>());
        Assert.True(file["equal"]!.GetValue<bool>());
        Assert.Equal("with-bom", file["card"]!["slug"]!.GetValue<string>());
        Assert.NotEmpty(file["spans"]!.AsArray());
    }

    [Fact]
    public async Task CardFile_OtherScope_NotFound()
    {
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Cards = new Dictionary<string, IReadOnlyList<(string, string)>>
            {
                ["work"] =
                [
                    ("client-rollout.md",
                        "---\nname: client-rollout\ndescription: How the rollout runs\nmetadata:\n  type: project\n---\n\nThe rollout goes region by region.\n")
                ]
            }
        });
        var id = await CardIdAsync(h, new { project = "WK" }, "client-rollout");

        var body = await h.QueryAsync("query($c: ID!) { cardFile(card: $c, scope: { }) { bytesBase64 card { slug } } }",
            new { c = id });

        Assert.Equal("NOT_FOUND", Code(body));
        Assert.DoesNotContain("region", body!.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task History_Paged_NewestFirst()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = (await AddAsync(h, cs.Key, 1))[0];
        var revision = fact.Revision;
        for (var i = 0; i < 24; i++)
            revision = (await MemoryOf(h).UpdateFactAsync(new FactRef(fact.Id),
                new FactPatch(Kind: $"kind-{(char)('a' + i)}"), revision, ChangeContext.Owner, Ct)).Revision;
        var query = "query($d: String!, $a: String) { fact(displayId: $d, scope: { project: \"" + cs.Key +
                    "\" }) { history(after: $a) "
                    + "{ totalCount pageInfo { hasNextPage endCursor } edges { cursor node { seq op by { at agent } changes { field from to } } } } } }";

        var first = (await h.QueryAsync(query, new { d = fact.DisplayId }))!["data"]!["fact"]!["history"]!;
        var second =
            (await h.QueryAsync(query,
                new { d = fact.DisplayId, a = first["pageInfo"]!["endCursor"]!.GetValue<string>() }))!["data"]!["fact"]!
            ["history"]!;

        Assert.Equal(25, first["totalCount"]!.GetValue<int>());
        var seqs = Edges(first).Concat(Edges(second)).Select(e => e!["node"]!["seq"]!.GetValue<long>()).ToList();
        Assert.Equal(20, Edges(first).Count);
        Assert.True(first["pageInfo"]!["hasNextPage"]!.GetValue<bool>());
        Assert.Equal(5, Edges(second).Count);
        Assert.False(second["pageInfo"]!["hasNextPage"]!.GetValue<bool>());
        Assert.Equal(seqs.OrderDescending(), seqs);
        Assert.Equal(25, seqs.Distinct().Count());
        Assert.Contains(Edges(first)[0]!["node"]!["changes"]!.AsArray(),
            c => c!["field"]!.GetValue<string>() == "kind");
    }

    [Fact]
    public async Task AsOf_BeforeCreation_Null()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = (await AddAsync(h, cs.Key, 1))[0];
        var query = "query($d: String!, $t: DateTime!) { fact(displayId: $d, scope: { project: \"" + cs.Key +
                    "\" }) { asOf(at: $t) { seq text revision freshness } } }";

        var before = await h.QueryAsync(query, new { d = fact.DisplayId, t = fact.ValidFrom.AddDays(-1) });
        var after = await h.QueryAsync(query, new { d = fact.DisplayId, t = fact.ValidFrom.AddMinutes(1) });

        Assert.Null(before?["errors"]);
        Assert.Null(before!["data"]!["fact"]!["asOf"]);
        Assert.Equal("fact 1", after!["data"]!["fact"]!["asOf"]!["text"]!.GetValue<string>());
        Assert.True(after["data"]!["fact"]!["asOf"]!["seq"]!.GetValue<long>() > 0);
    }
}
