using System.Text;
using AgentsHub.Core;
using AgentsHub.Memory;
using AgentsHub.Memory.Import;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactScopeKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The site's memory scope: a card is seen only with a directory of the scope and every fact it holds, a path or a
///     name only with what the scope sees, and every count only what it sees. One seeded hub.
/// </summary>
public sealed class GraphqlFactScopeTableTests(SharedWorld world) : IClassFixture<SharedWorld>
{
    [Fact]
    public async Task EveryListAndField_FourScopes_ExactVisibleSet()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;
        var k2 = s.Cards["shared-b"].Path;
        var allCards = s.Cards.Keys.ToList();
        var roots = h.Services.GetRequiredService<MemoryConfig>().Roots;
        var importer = h.Services.GetRequiredService<IMemoryImporter>();
        // every card's site id, from the listings of the scopes that see them
        var siteIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var scope in new object[] { new { }, new { org = "Acme" } })
        {
            var listing =
                await h.QueryAsync("query($s: FactScopeInput!) { memoryCards(scope: $s) { items { id slug } } }",
                    new { s = scope });
            NoErrors(listing);
            foreach (var c in listing!["data"]!["memoryCards"]!["items"]!.AsArray())
                siteIds[c!["slug"]!.GetValue<string>()] = c["id"]!.GetValue<string>();
        }

        Assert.Equal(allCards.Order(StringComparer.Ordinal), siteIds.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(0,
            await ReadAsync(h,
                (db, c) => db.CardFacts.CountAsync(cf => cf.CardId == s.Cards["empty-note"].Id && !cf.IsRemoved, c)));
        Assert.NotNull(s[Old].ValidTo);

        foreach (var row in Table)
        {
            var body = await h.QueryAsync(ScopeQuery, new { s = row.Scope, l = s[Shared].DisplayId });
            NoErrors(body);
            var data = body!["data"]!;
            var json = body.ToJsonString();
            var listed = data["memoryCards"]!["items"]!.AsArray().Select(c => c!["slug"]!.GetValue<string>())
                .Order(StringComparer.Ordinal).ToList();
            Assert.True(row.Cards.SequenceEqual(listed), $"{row.Name}: cards {string.Join(", ", listed)}");
            Assert.Equal(row.Cards.Length, data["memoryCards"]!["totalCount"]!.GetValue<int>());
            var seenFacts = data["facts"]!["edges"]!.AsArray().Select(e => e!["node"]!["text"]!.GetValue<string>())
                .Order(StringComparer.Ordinal).ToList();
            Assert.True(row.Facts.Order(StringComparer.Ordinal).SequenceEqual(seenFacts),
                $"{row.Name}: facts {string.Join(" | ", seenFacts)}");
            Assert.Equal((row.FileOwned, row.Conflicts),
                (data["factCounts"]!["fileOwned"]!.GetValue<int>(), data["factCounts"]!["conflicts"]!.GetValue<int>()));
            var conflictCards = data["memoryConflicts"]!.AsArray().Select(k => k!["card"]!["slug"]!.GetValue<string>())
                .Order(StringComparer.Ordinal).ToList();
            Assert.True(row.ConflictCards.SequenceEqual(conflictCards),
                $"{row.Name}: conflicts on {string.Join(", ", conflictCards)}");
            var review = data["importReview"]!;
            Assert.Equal(row.Directories, review["directories"]!.GetValue<int>());
            var unresolved = review["unresolved"]!.AsArray().Select(u => u!["card"]!.GetValue<string>()).ToList();
            Assert.Equal(unresolved.Count, review["unresolvedCount"]!.GetValue<int>());
            var verified = await importer.VerifyAsync(new MemoryImportOptions(
                [.. roots.Where(r => row.Roots.Contains(Path.GetFileName(Path.TrimEndingDirectorySeparator(r.Path))))],
                false)
            { Configured = roots }, Ct);
            Assert.True(verified.SourceLines > 0);
            Assert.Equal(verified.SourceLines, review["sourceLines"]!.GetValue<int>());

            var fact = data["fact"];
            if (row.Shared is null)
            {
                Assert.Null(fact);
            }
            else
            {
                Assert.True(
                    row.Shared.SequenceEqual(fact!["cards"]!.AsArray().Select(c => c!["slug"]!.GetValue<string>())),
                    $"{row.Name}: L's cards");
                Assert.Equal(row.Shared.Length, fact["cardCount"]!.GetValue<int>());
                Assert.Equal(row.SharedOwner, fact["owner"]!.GetValue<string>());
                Assert.Equal("card", fact["source"]!["kind"]!.GetValue<string>());
                Assert.Equal(row.SourceIsP2 ? k2 : null, fact["source"]!["ref"]?.GetValue<string>());
                Assert.Equal(row.SourceIsP2 ? k2 : null, fact["fileOwnedPath"]?.GetValue<string>());
                Assert.Equal(row.Conflicts > 0 ? "shared-b" : null,
                    fact["conflict"]?["card"]?["slug"]?.GetValue<string>());
            }

            // nothing of a card the scope does not see, by slug or by path
            foreach (var hidden in allCards.Except(row.Cards))
            {
                Assert.DoesNotContain(Path.GetFileName(s.Cards[hidden].Path), json, StringComparison.OrdinalIgnoreCase);
                var file = await h.QueryAsync(
                    "query($c: ID!, $s: FactScopeInput!) { cardFile(card: $c, scope: $s) { sha256 } }",
                    new { c = siteIds[hidden], s = row.Scope });
                Assert.True(Code(file) == "NOT_FOUND", $"{row.Name}: cardFile({hidden}) {file?.ToJsonString()}");
                var filtered = await h.QueryAsync(
                    "query($c: ID!, $s: FactScopeInput!) { facts(filter: { scope: $s, card: $c }) { totalCount } }",
                    new { c = siteIds[hidden], s = row.Scope });
                Assert.True(Code(filtered) == "NOT_FOUND",
                    $"{row.Name}: facts(card: {hidden}) {filtered?.ToJsonString()}");
                var counted = await h.QueryAsync(
                    "query($c: ID!, $s: FactScopeInput!) { factCounts(filter: { scope: $s, card: $c }) { total } }",
                    new { c = siteIds[hidden], s = row.Scope });
                Assert.True(Code(counted) == "NOT_FOUND",
                    $"{row.Name}: factCounts(card: {hidden}) {counted?.ToJsonString()}");
            }

            foreach (var seen in row.Cards)
            {
                var file = await h.QueryAsync(
                    "query($c: ID!, $s: FactScopeInput!) { cardFile(card: $c, scope: $s) { card { slug project { key } } } }",
                    new { c = siteIds[seen], s = row.Scope });
                NoErrors(file);
                Assert.Equal(seen, file!["data"]!["cardFile"]!["card"]!["slug"]!.GetValue<string>());
            }
        }
    }

    [Fact]
    public async Task CardProject_OnlyFromADirectoryOfTheScope()
    {
        var s = await world.GetAsync(() => SeedAsync(), w => w.Hub.DisposeAsync());
        var h = s.Hub;

        var body = await h.QueryAsync(
            "query($l: String!) { wk: memoryCards(scope: { project: \"WK\" }) { items { slug project { key } } } "
            + "p2: memoryCards(scope: { project: \"P2\" }) { items { slug project { key } } } "
            + "fact(displayId: $l, scope: { project: \"WK\" }) { cards { slug project { key } } } }",
            new { l = s[Shared].DisplayId });

        NoErrors(body);

        string? ProjectOf(string list, string slug)
        {
            return body!["data"]![list]!["items"]!.AsArray().Single(c => c!["slug"]!.GetValue<string>() == slug)!
                ["project"]?["key"]?.GetValue<string>();
        }

        Assert.Equal("WK", ProjectOf("wk", "shared-a"));
        Assert.Equal(P2, ProjectOf("p2", "shared-b"));
        Assert.Null(ProjectOf("wk", "org-wide"));
        // the user card is the scope's through a personal directory the work view does not own, so no project is named there
        Assert.Null(ProjectOf("wk", "owner-prefs"));
        var mine = await h.QueryAsync(
            "query($u: String!, $c: ID!) { mine: memoryCards(scope: { }) { items { slug project { key } } } "
            + "fact(displayId: $u, scope: { project: \"WK\" }) { cards { slug project { key } } } "
            + "cardFile(card: $c, scope: { project: \"WK\" }) { card { slug project { key } } } }",
            new
            {
                u = s[U].DisplayId,
                c = Convert.ToBase64String(Encoding.UTF8.GetBytes($"MemoryCard:{s.Cards["owner-prefs"].Id}"))
            });
        NoErrors(mine);
        Assert.Equal("DM",
            mine!["data"]!["mine"]!["items"]!.AsArray().Single(c => c!["slug"]!.GetValue<string>() == "owner-prefs")!
                ["project"]?["key"]?.GetValue<string>());
        var shown = Assert.Single(mine["data"]!["fact"]!["cards"]!.AsArray())!;
        Assert.Equal("owner-prefs", shown["slug"]!.GetValue<string>());
        Assert.Null(shown["project"]);
        Assert.Equal("owner-prefs", mine["data"]!["cardFile"]!["card"]!["slug"]!.GetValue<string>());
        Assert.Null(mine["data"]!["cardFile"]!["card"]!["project"]);
        var cards = body!["data"]!["fact"]!["cards"]!.AsArray();
        Assert.Equal(["WK"], cards.Select(c => c!["project"]?["key"]?.GetValue<string>()));
        Assert.DoesNotContain("\"P2\"", body["data"]!["wk"]!.ToJsonString() + cards.ToJsonString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Merge_WithoutTheProof_SaysNothingOfTheFacts()
    {
        // writes a grant and merges: a hub of its own, never the class's read-only one
        var s = await SeedAsync();
        await using var h = s.Hub;
        const string Merge =
            "mutation($a: ID!, $b: ID!, $g: String!) { mergeFacts(a: $a, b: $b, grant: $g) { displayId } }";
        var known = await h.QueryAsync("query($d: String!) { fact(displayId: $d, scope: { org: \"Acme\" }) { id } }",
            new { d = s[M].DisplayId });
        NoErrors(known);
        Assert.Equal(FactId(s[M].DisplayId), known!["data"]!["fact"]!["id"]!.GetValue<string>());
        Assert.NotNull(s[Old].ValidTo);
        Assert.NotEqual(s[M].OrgId, s[U].OrgId);

        var answers = new List<(string? Code, string? Message)>();
        foreach (var other in new[] { s[X].DisplayId, "F-999999", s[Old].DisplayId, s[U].DisplayId, s[M].DisplayId })
        {
            var body = await h.QueryAsync(Merge, new { a = FactId(s[M].DisplayId), b = FactId(other), g = "x" });
            answers.Add((Code(body), body?["errors"]?[0]?["message"]?.GetValue<string>()));
        }

        Assert.All(answers, a => Assert.Equal(OwnerRule.StepUpRequired, a.Code));
        Assert.Single(answers.Select(a => a.Message).Distinct());
        // the proof given, the pair is still answered for what it is, and the grant is kept for a pair that does not merge
        var subject = MemoryActions.MergeSubject(new FactRef(s[M].Id), new FactRef(999999));
        var grant = await h.StepUpAsync(OwnerActions.MergeFacts, subject);
        Assert.Equal("NOT_FOUND",
            Code(await h.QueryAsync(Merge, new { a = FactId(s[M].DisplayId), b = FactId("F-999999"), g = grant })));
        Assert.Equal("NOT_FOUND",
            Code(await h.QueryAsync(Merge, new { a = FactId(s[M].DisplayId), b = FactId("F-999999"), g = grant })));
    }
}
