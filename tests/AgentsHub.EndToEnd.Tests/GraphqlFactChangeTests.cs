using System.Buffers.Text;
using System.Text;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Memory;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Search;
using AgentsHub.Sessions;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Fact changes and activity as GraphQL and the capsule show them, on one shared hub.</summary>
public sealed class GraphqlFactChangeTests(SharedMemoryHub shared) : IClassFixture<SharedMemoryHub>
{
    private const string ChangedQuery =
        "query($a: Long!, $u: Long!, $f: FactFilterInput!) { changedFacts(afterSeq: $a, untilSeq: $u, filter: $f) "
        + "{ untilSeq truncated facts { matches group orderKey { stale updatedAt rowId ordinal } fact { displayId text } } } }";

    [Fact]
    public async Task ChangedFacts_VerifyOnLoadedFact_MatchesFalseUnderStaleOnly()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = (await AddAsync(h, cs.Key, 1))[0];
        await MemoryOf(h).MarkStaleAsync([fact.Id], "changed", ChangeContext.Owner, Ct);
        var before = Seq(h);
        await MemoryOf(h).MarkVerifiedAsync(fact.Id, h.Hub.Time.GetUtcNow(), ChangeContext.Owner, Ct);

        var body = await h.QueryAsync(ChangedQuery,
            new { a = before, u = Seq(h), f = new { scope = new { project = cs.Key }, staleOnly = true } });

        NoErrors(body);
        var changed = Assert.Single(body!["data"]!["changedFacts"]!["facts"]!.AsArray());
        Assert.Equal(fact.DisplayId, changed!["fact"]!["displayId"]!.GetValue<string>());
        Assert.False(changed["matches"]!.GetValue<bool>());
        Assert.False(body["data"]!["changedFacts"]!["truncated"]!.GetValue<bool>());
    }

    [Fact]
    public async Task FactActivity_TheScopesFactChanges_NoOtherProjectsFact()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var other = await shared.ProjectAsync();
        var hidden = (await AddAsync(h, other.Key, 1))[0];
        var own = (await AddAsync(h, cs.Key, 1))[0];
        await MemoryOf(h).MarkStaleAsync([own.Id], "the cited file changed", ChangeContext.Owner, Ct);

        var body = await h.QueryAsync(
            "query($s: FactScopeInput!) { factActivity(scope: $s, first: 50) { edges { node { id factDisplayId what by at } } "
            + "pageInfo { hasNextPage } } }", new { s = new { project = cs.Key } });

        NoErrors(body);
        var rows = body!["data"]!["factActivity"]!["edges"]!.AsArray()
            .Select(e => (Id: e!["node"]!["factDisplayId"]!.GetValue<string>(), What: e["node"]!["what"]!.GetValue<string>()))
            .ToList();
        Assert.Equal([(own.DisplayId, "fact stale: the cited file changed"), (own.DisplayId, "new fact")], rows.Take(2));
        Assert.DoesNotContain(rows, r => string.Equals(r.Id, hidden.DisplayId, StringComparison.Ordinal));
    }

    // a stale reason on the feed redacts the source files of roots the scope does not own
    [Fact]
    public async Task FactActivity_StaleReasonNamingAHiddenSource_Redacted()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var own = (await AddAsync(h, cs.Key, 1))[0];
        var hidden = CardFingerprinter.NodeKey(Path.Combine(h.Root("work"), "secret-card.md"));
        await MemoryOf(h).MarkStaleAsync([own.Id], $"x.md changed; {hidden} changed; {hidden} gone",
            ChangeContext.Owner, Ct);

        var body = await h.QueryAsync(
            "query($s: FactScopeInput!) { factActivity(scope: $s, first: 1) { edges { node { factDisplayId what } } } }",
            new { s = new { project = cs.Key } });

        NoErrors(body);
        var row = Assert.Single(body!["data"]!["factActivity"]!["edges"]!.AsArray())!["node"]!;
        Assert.Equal((own.DisplayId, "fact stale: x.md changed; (outside this scope) changed; (outside this scope) gone"),
            (row["factDisplayId"]!.GetValue<string>(), row["what"]!.GetValue<string>()));
        Assert.DoesNotContain("secret-card", body.ToJsonString(), StringComparison.OrdinalIgnoreCase);
    }

    // the session capsule redacts a stale reason's files of roots the session's project does not own, on every line
    [Fact]
    public async Task Capsule_StaleReasonNamingAHiddenSource_Redacted()
    {
        var h = shared.Hub;
        var own = (await AddAsync(h, MemoryHub.PersonalProject, 1, "capsule reason"))[0];
        var hidden = CardFingerprinter.NodeKey(Path.Combine(h.Root("work"), "secret-card.md"));
        var seen = CardFingerprinter.NodeKey(Path.Combine(h.Root("personal"), "seen.md"));
        await MemoryOf(h).MarkStaleAsync([own.Id], $"{hidden} gone", ChangeContext.Owner, Ct);
        await MemoryOf(h).MarkStaleAsync([own.Id], $"{seen} changed", ChangeContext.Owner, Ct);

        var capsule = await h.Services.GetRequiredService<ISessionService>()
            .PeekAsync(new CapsuleRequest(null, h.Root("personal-repo"), []), Ct);

        var line = capsule.Text.Split('\n')
            .SingleOrDefault(l => l.TrimStart().StartsWith(own.DisplayId + ",", StringComparison.Ordinal));
        Assert.True(line is not null, capsule.Text);
        Assert.Contains($"fact stale: (outside this scope) gone; {seen[..20]}", line, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-card", capsule.Text, StringComparison.OrdinalIgnoreCase);
    }

    public static TheoryData<string, string, string, bool> CommitKeys()
    {
        return new TheoryData<string, string, string, bool>
        {
            // a commit key "<repository>@<hash>" of the other organisation's repository, both ways
            { MemoryHub.PersonalProject, "personal-repo", "{work-repo}@abc1234 gone", true },
            { MemoryHub.WorkProject, "work-repo", "{personal-repo}@abc1234 gone", true },
            // positive controls: a commit key of the project's own repository; '@' in a folder name is no commit key
            { MemoryHub.PersonalProject, "personal-repo", "{personal-repo}@abc1234 gone", false },
            { MemoryHub.PersonalProject, "personal-repo", "{work-repo}@x/f.cs changed", false }
        };
    }

    // a commit key "<repository>@<hash>" of a hidden repository is redacted
    [Theory]
    [MemberData(nameof(CommitKeys))]
    public async Task Capsule_StaleReasonNamingACommitKey_JudgedByItsRepository(string project, string cwd,
        string reason, bool redacted)
    {
        var h = shared.Hub;
        var said = reason
            .Replace("{work-repo}", CardFingerprinter.NodeKey(h.Root("work-repo")).TrimEnd('/'),
                StringComparison.Ordinal)
            .Replace("{personal-repo}", CardFingerprinter.NodeKey(h.Root("personal-repo")).TrimEnd('/'),
                StringComparison.Ordinal);
        var own = (await AddAsync(h, project, 1, "commit key " + reason))[0];
        await MemoryOf(h).MarkStaleAsync([own.Id], said, ChangeContext.Owner, Ct);

        var capsule = await h.Services.GetRequiredService<ISessionService>()
            .PeekAsync(new CapsuleRequest(null, h.Root(cwd), []), Ct);

        var line = capsule.Text.Split('\n')
            .SingleOrDefault(l => l.TrimStart().StartsWith(own.DisplayId + ",", StringComparison.Ordinal));
        Assert.True(line is not null, capsule.Text);
        Assert.Contains(redacted ? "fact stale: (outside this scope) gone" : "fact stale: " + said[..20], line,
            StringComparison.Ordinal);
        Assert.Equal(redacted, !line.Contains(said[..20], StringComparison.Ordinal));
    }

    [Fact]
    public async Task FactActivity_SecondReasonOnAStaleFact_SaidStale()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var own = (await AddAsync(h, cs.Key, 1))[0];
        await MemoryOf(h).MarkStaleAsync([own.Id], "first reason", ChangeContext.Owner, Ct);
        await MemoryOf(h).MarkStaleAsync([own.Id], "second reason", ChangeContext.Owner, Ct);

        var body = await h.QueryAsync(
            "query($s: FactScopeInput!) { factActivity(scope: $s, first: 1) { edges { node { factDisplayId what } } } }",
            new { s = new { project = cs.Key } });

        NoErrors(body);
        var row = Assert.Single(body!["data"]!["factActivity"]!["edges"]!.AsArray())!["node"]!;
        Assert.Equal((own.DisplayId, "fact stale: first reason; second reason"),
            (row["factDisplayId"]!.GetValue<string>(), row["what"]!.GetValue<string>()));
    }

    [Fact]
    public async Task FactActivity_ScanWithNoVisibleRow_EmptyPageStillCarriesTheCursorOn()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var own = (await AddAsync(h, cs.Key, 1))[0];
        // more change rows than one page scans, of a fact no scope sees (no such fact), newer than the scope's own row
        await using (var c = HubDb.Open(new HubDbOptions { Path = h.Hub.DataPath }, false))
        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                              WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 4001)
                              INSERT INTO log_Change (At, Entity, EntityId, Op, After) SELECT 0, 'fact', 999999999, 'update', '{}' FROM n
                              """;
            Assert.Equal(4001, await cmd.ExecuteNonQueryAsync(Ct));
        }

        const string Query = "query($s: FactScopeInput!, $a: String) { factActivity(scope: $s, first: 50, after: $a) "
                             + "{ edges { node { factDisplayId } } pageInfo { hasNextPage endCursor } } }";
        var first = (await h.QueryAsync(Query, new { s = new { project = cs.Key }, a = (string?)null }))!["data"]![
            "factActivity"]!;
        Assert.Empty(first["edges"]!.AsArray());
        Assert.True(first["pageInfo"]!["hasNextPage"]!.GetValue<bool>());
        var cursor = first["pageInfo"]!["endCursor"]?.GetValue<string>();
        Assert.NotNull(cursor);

        var next = (await h.QueryAsync(Query, new { s = new { project = cs.Key }, a = cursor }))!["data"]![
            "factActivity"]!;
        Assert.Equal(own.DisplayId,
            Assert.Single(next["edges"]!.AsArray())!["node"]!["factDisplayId"]!.GetValue<string>());
    }

    /// <summary>A facts cursor is base64url of <c>fs:&lt;FactKey JSON&gt;</c>.</summary>
    private static JsonNode CursorKey(string cursor)
    {
        var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor));
        Assert.StartsWith("fs:", text, StringComparison.Ordinal);
        return JsonNode.Parse(text[3..])!;
    }

    [Fact]
    public async Task ChangedFacts_CarryGroupAndTheListsOrderKey()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var own = await AddAsync(h, cs.Key, 3);
        var loose = await MemoryOf(h)
            .AddFactAsync(new NewFact(cs.OrgId, null, FactType.User, "A personal fact of no card."),
                ChangeContext.Owner, Ct);
        var before = Seq(h);
        await MemoryOf(h).MarkStaleAsync([own[1].Id, loose.Id], "changed", ChangeContext.Owner, Ct);
        var filter = new { scope = new { project = cs.Key } };

        var changed =
            (await h.QueryAsync(ChangedQuery, new { a = before, u = Seq(h), f = filter }))!["data"]!["changedFacts"]!
            ["facts"]!.AsArray();
        var list = Edges(await FactsAsync(h, filter));

        Assert.Equal(2, changed.Count);
        foreach (var c in changed)
        {
            var edge = list.Single(e =>
                string.Equals(e!["node"]!["displayId"]!.GetValue<string>(), c!["fact"]!["displayId"]!.GetValue<string>(), StringComparison.Ordinal));
            Assert.True(c!["matches"]!.GetValue<bool>());
            Assert.Equal(edge!["group"]!.GetValue<string>(), c["group"]!.GetValue<string>());
            Assert.True(JsonNode.DeepEquals(edge["orderKey"], c["orderKey"]), $"{edge["orderKey"]} vs {c["orderKey"]}");
            var key = CursorKey(edge["cursor"]!.GetValue<string>());
            Assert.Equal(key["Id"]!.GetValue<long>(), c["orderKey"]!["rowId"]!.GetValue<long>());
            Assert.Equal(key["Stale"]!.GetValue<bool>(), c["orderKey"]!["stale"]!.GetValue<bool>());
            Assert.Equal(key["UpdatedAt"]!.GetValue<DateTimeOffset>(),
                c["orderKey"]!["updatedAt"]!.GetValue<DateTimeOffset>());
            Assert.Equal(key["Ordinal"]!.GetValue<int>(), c["orderKey"]!["ordinal"]!.GetValue<int>());
        }

        Assert.Equal("EVERYWHERE",
            changed.Single(c => string.Equals(c!["fact"]!["displayId"]!.GetValue<string>(), loose.DisplayId, StringComparison.Ordinal))!["group"]!
                .GetValue<string>());
        Assert.Equal("OWN",
            changed.Single(c => string.Equals(c!["fact"]!["displayId"]!.GetValue<string>(), own[1].DisplayId, StringComparison.Ordinal))!["group"]!
                .GetValue<string>());
    }

    [Fact]
    public async Task ChangedFacts_OutOfScope_NeverShown_NotEvenAsTruncated()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var wk = await shared.ProjectAsync(DataClass.Work);
        var before = Seq(h);
        var work = await AddAsync(h, wk.Key, 205, "work fact");
        var mine = await MemoryOf(h)
            .AddFactAsync(new NewFact(cs.OrgId, null, FactType.User, "A personal fact of no card."),
                ChangeContext.Owner, Ct);
        var until = Seq(h);

        var body = await h.QueryAsync(ChangedQuery, new { a = before, u = until, f = new { scope = new { } } });

        NoErrors(body);
        var answer = body!["data"]!["changedFacts"]!;
        Assert.Equal(mine.DisplayId,
            Assert.Single(answer["facts"]!.AsArray())!["fact"]!["displayId"]!.GetValue<string>());
        Assert.False(answer["truncated"]!.GetValue<bool>());
        Assert.Equal(until, answer["untilSeq"]!.GetValue<long>());
        Assert.DoesNotContain("work fact", answer.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain($"\"{work[0].DisplayId}\"", answer.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChangedFacts_StoppedShort_Truncated_OutOfScopeStillHidden()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var wk = await shared.ProjectAsync(DataClass.Work);
        var before = Seq(h);
        var work = await AddAsync(h, wk.Key, 205, "work fact");
        var personal = cs.OrgId;
        for (var i = 0; i < 205; i++)
            await MemoryOf(h).AddFactAsync(new NewFact(personal, null, FactType.User, $"A personal fact {i}."),
                ChangeContext.Owner, Ct);
        var until = Seq(h);

        var body = await h.QueryAsync(ChangedQuery, new { a = before, u = until, f = new { scope = new { } } });

        NoErrors(body);
        var answer = body!["data"]!["changedFacts"]!;
        Assert.True(answer["truncated"]!.GetValue<bool>());
        Assert.True(answer["untilSeq"]!.GetValue<long>() < until);
        Assert.InRange(answer["facts"]!.AsArray().Count, 1, 200);
        Assert.DoesNotContain("work fact", answer.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain($"\"{work[0].DisplayId}\"", answer.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImportReview_LineTotals_AndSwitchedCount()
    {
        await using var h = await MemoryHub.StartAsync("bom.md", "why-how.md", "work/plain-lf.md");
        const string Query =
            "query { importReview(scope: { project: \"DM\" }) { sourceLines linesLanded unresolvedCount unresolved { kind card } "
            + "similarCount vectorsUsed switched directories } }";
        var lines = new[] { "bom.md", "why-how.md" }.Sum(f =>
            CardParser.TryDecode(f, File.ReadAllBytes(Path.Combine(h.Root("personal"), f)), out var s)
                ? new CardParser().Parse(s!).Lines.Count
                : -1000);

        var body = await h.QueryAsync(Query);

        NoErrors(body);
        var review = body!["data"]!["importReview"]!;
        Assert.Equal(lines, review["sourceLines"]!.GetValue<int>());
        Assert.Equal(lines, review["linesLanded"]!.GetValue<int>());
        Assert.Equal(0, review["unresolvedCount"]!.GetValue<int>());
        Assert.False(review["vectorsUsed"]!.GetValue<bool>());
        Assert.Equal((1, 0), (review["directories"]!.GetValue<int>(), review["switched"]!.GetValue<int>()));

        await FlipEveryDirectoryAsync(h);
        var flipped = (await h.QueryAsync(Query))!["data"]!["importReview"]!;
        Assert.Equal((1, 1), (flipped["directories"]!.GetValue<int>(), flipped["switched"]!.GetValue<int>()));
    }

    [Fact]
    public async Task ImportReview_KeptPairLeftOut()
    {
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Args = ["--Search:Enabled=true"],
            Configure = b => b.Services.AddSingleton(s => new SimilarFacts(s.GetRequiredService<IFactEmbeddingStore>(),
                s.GetRequiredService<IMemoryService>(), "test-model"))
        });
        var facts = await AddAsync(h, "DM", 4);
        var store = h.Services.GetRequiredService<IFactEmbeddingStore>();
        var pending = (await store.PendingAsync("test-model", 50, Ct)).ToDictionary(p => p.FactId);
        float[][] vectors = [[1, 0], [1, 0], [0, 1], [0, 1]];
        await store.SaveAsync("test-model",
            [.. facts.Select((f, i) => (pending[f.Id], (ReadOnlyMemory<float>)vectors[i]))], ChangeContext.Owner, Ct);
        await MemoryOf(h)
            .DismissSimilarAsync(new FactRef(facts[0].Id), new FactRef(facts[1].Id), ChangeContext.Owner, Ct);

        var body = await h.QueryAsync("query { importReview(scope: { project: \"DM\" }) { vectorsUsed similarCount "
                                      + "similar { score a { displayId } b { displayId } merge { action subject } } } }");

        NoErrors(body);
        var review = body!["data"]!["importReview"]!;
        Assert.True(review["vectorsUsed"]!.GetValue<bool>());
        Assert.Equal(1, review["similarCount"]!.GetValue<int>());
        var pair = Assert.Single(review["similar"]!.AsArray());
        Assert.Equal((facts[2].DisplayId, facts[3].DisplayId),
            (pair!["a"]!["displayId"]!.GetValue<string>(), pair["b"]!["displayId"]!.GetValue<string>()));
        Assert.Equal("merge-facts", pair["merge"]!["action"]!.GetValue<string>());
        Assert.Equal(MemoryActions.MergeSubject(new FactRef(facts[2].Id), new FactRef(facts[3].Id)),
            pair["merge"]!["subject"]!.GetValue<string>());
    }

    [Fact]
    public async Task MemoryOff_MemoryEnabledFalse_FactsRefused()
    {
        Assert.True(
            (await shared.Hub.QueryAsync("query { memoryEnabled }"))!["data"]!["memoryEnabled"]!.GetValue<bool>());
        // a well-formed card id: the Memory-off hub holds no card under any id, so a hub with cards started only to read one adds nothing
        var card = Convert.ToBase64String(Encoding.UTF8.GetBytes("MemoryCard:1"));
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions { Memory = false });

        var enabled = await h.QueryAsync("query { memoryEnabled }");
        Assert.Null(enabled?["errors"]);
        Assert.False(enabled!["data"]!["memoryEnabled"]!.GetValue<bool>());
        foreach (var query in new[]
                 {
                     "query { facts(filter: { scope: { } }) { totalCount } }",
                     "query { factCounts(filter: { scope: { } }) { total } }",
                     "query { fact(displayId: \"F-1\", scope: { }) { text } }",
                     "query { memoryCards(scope: { }) { totalCount } }",
                     "query { memoryConflicts(scope: { }) { notice } }",
                     "query { changedFacts(afterSeq: 0, untilSeq: 0, filter: { scope: { } }) { truncated } }",
                     "query { importReview(scope: { }) { sourceLines } }",
                     $"query {{ cardFile(card: \"{card}\", scope: {{ }}) {{ size }} }}"
                 })
        {
            var body = await h.QueryAsync(query);
            Assert.Equal("REFUSED", Code(body));
            Assert.Equal("memory is not enabled on this hub", Message(body));
        }
    }

    [Fact]
    public async Task NodeQuery_FactId_Null()
    {
        await using var h = await MemoryHub.StartAsync("bom.md");
        var edge = Edges(await FactsAsync(h, new { scope = new { project = "DM" } }))[0]!;
        var factId = edge["node"]!["id"]!.GetValue<string>();
        var cardId = await CardIdAsync(h, new { project = "DM" }, "with-bom");
        var fact = edge["node"]!["rowId"]!.GetValue<long>();
        await SeedConflictAsync(h, await OrgAsync(h, "Personal"), await CardRowAsync(h, "with-bom"), null, fact);
        var conflictId =
            (await h.QueryAsync("query { memoryConflicts(scope: { project: \"DM\" }) { id } }"))!["data"]![
                "memoryConflicts"]![0]!["id"]!
            .GetValue<string>();

        foreach (var id in new[] { factId, cardId, conflictId })
        {
            var body = await h.QueryAsync(
                "query($id: ID!) { node(id: $id) { id ... on Fact { text } ... on MemoryCard { slug } "
                + "... on FactConflict { hubText } } }", new { id });
            NoErrors(body);
            Assert.Null(body!["data"]!["node"]);
        }
    }
}
