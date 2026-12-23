using System.Diagnostics.CodeAnalysis;
using System.Text;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed partial class Runs : ImportTests
    {
        [Fact]
        public async Task GraphFailsInPhase2_NextRunCompletesTheGraph()
        {
            await StartAsync();
            var flaky = new TestGraph(_graph) { FailOnce = origin => string.Equals(origin, "parser:holds", StringComparison.Ordinal) };
            await Assert.ThrowsAsync<IOException>(() =>
                Importer(flaky).ImportAsync(Roots(), ChangeContext.Owner, None));
            Assert.Equal(8, await ReadAsync(db => db.Cards.CountAsync()));
            await Importer(flaky).ImportAsync(Roots(), ChangeContext.Owner, None);
            await AssertGraphCompleteAsync();
            var rows = await LogCountAsync();
            await ImportAsync();
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task GraphFailsAfterTheCards_LinksAndCitationsCompletedNextRun()
        {
            await StartAsync();
            var flaky = new TestGraph(_graph) { FailOnce = origin => string.Equals(origin, "parser:links", StringComparison.Ordinal) };
            await Assert.ThrowsAsync<IOException>(() =>
                Importer(flaky).ImportAsync(Roots(), ChangeContext.Owner, None));
            await ImportAsync();
            await AssertGraphCompleteAsync();
            var links = await _graph.NeighborsAsync(CardRef(Path.Combine(Personal, "kettle.md")), 1,
                [EdgeKinds.LinksTo], 20, None, WalkDirection.Out);
            Assert.Equal(3, links.Count);
            Assert.Single(await _graph.EdgesToAsync([CardRef(Path.Combine(Personal, "commit-style.md"))],
                EdgeKinds.Cites, None));
        }

        [Fact]
        public async Task DanglingLink_ResolvedByCardAddedLater()
        {
            await StartAsync();
            await ImportAsync();
            var kettle = CardRef(Path.Combine(Personal, "kettle.md"));
            var before = await _graph.NeighborsAsync(kettle, 1, [EdgeKinds.LinksTo], 20, None, WalkDirection.Out);
            var dangling = Assert.Single(before, n => n.Node.Ref == new NodeRef(NodeKinds.CardRef, "no-such-card"));
            Assert.Equal(("parser:links", kettle.Key), (dangling.Origin, dangling.SourcePath));
            Assert.True(dangling.Node.IsUnresolved);

            var added = Path.Combine(Personal, "no-such-card.md");
            await File.WriteAllTextAsync(added, CardText("no-such-card", "It exists now.", "user"), TestContext.Current.CancellationToken);
            var r = await ImportAsync();
            Assert.DoesNotContain(r.Dangling, d => string.Equals(d.Slug, "no-such-card", StringComparison.Ordinal));
            var after = await _graph.NeighborsAsync(kettle, 1, [EdgeKinds.LinksTo], 20, None, WalkDirection.Out);
            Assert.Contains(after, n => n.Node.Ref == CardRef(added));
            Assert.DoesNotContain(after, n => n.Node.Ref == new NodeRef(NodeKinds.CardRef, "no-such-card"));
        }

        [Fact]
        public async Task IdempotencyKey_InTheContext_EveryRunStillRuns()
        {
            await StartAsync();
            var keyed = ChangeContext.Owner with { IdempotencyKey = "import-1" };
            await Importer().ImportAsync(Roots(), keyed, None);
            Assert.Equal(8, await ReadAsync(db => db.Cards.CountAsync()));
            await File.AppendAllTextAsync(Path.Combine(Work, "vpn.md"), "\nThe VPN has a backup gateway.\n", TestContext.Current.CancellationToken);
            var rows = await LogCountAsync();
            var dry = await Importer().ImportAsync(Roots(true), keyed, None);
            Assert.True(dry.DryRun);
            Assert.Equal(rows, await LogCountAsync());
            await Importer().ImportAsync(Roots(), keyed, None);
            Assert.True(await ReadAsync(db =>
                db.Facts.AnyAsync(f => f.Text == "The VPN has a backup gateway." && f.ValidTo == null)));
        }

        [Fact]
        public async Task MergeTarget_OnlyCardFacts_AgentFactNeverHeldOrRetired()
        {
            await StartAsync();
            var agent = await _memory.AddFactAsync(
                new NewFact(_personal, null, FactType.Feedback, "Commit subjects describe the diff."),
                ChangeContext.Hub, None);
            await ImportAsync();
            Assert.Equal(0, await ReadAsync(db => db.CardFacts.CountAsync(cf => cf.FactId == agent.Id)));
            var commitStyle = Path.Combine(Personal, "commit-style.md");
            await File.WriteAllTextAsync(commitStyle,
                (await File.ReadAllTextAsync(commitStyle, TestContext.Current.CancellationToken)).Replace("Commit subjects describe the diff.",
                    "Commit subjects are short.", StringComparison.Ordinal), TestContext.Current.CancellationToken);
            await ImportAsync();
            var kept = await ReadAsync(db => db.Facts.SingleAsync(f => f.Id == agent.Id));
            Assert.Equal((null, null), (kept.ValidTo, kept.RetireReason));
        }

        [Fact]
        public async Task ChangedCard_SharingAMergedFact_DoesNotRetireIt()
        {
            await StartAsync();
            await ImportAsync();
            var unlisted = Path.Combine(Personal, "unlisted.md");
            await File.WriteAllTextAsync(unlisted,
                (await File.ReadAllTextAsync(unlisted, TestContext.Current.CancellationToken))
                    .Replace("never amend a pushed commit\n**Why:** others hold the old history.\n\n", "",
                        StringComparison.Ordinal), TestContext.Current.CancellationToken);
            await ImportAsync();
            var fact = await ReadAsync(db => db.Facts.SingleAsync(f =>
                f.Text == "Never amend a pushed commit." && f.OrgId == _personal && f.ValidTo == null));
            Assert.Null(fact.RetireReason);
            var commitStyle = Path.Combine(Personal, "commit-style.md");
            Assert.Equal(await File.ReadAllTextAsync(commitStyle, TestContext.Current.CancellationToken), await RenderFromDbAsync(RealPaths.Resolve(commitStyle)));
            Assert.Equal(await File.ReadAllTextAsync(unlisted, TestContext.Current.CancellationToken), await RenderFromDbAsync(RealPaths.Resolve(unlisted)));
        }

        [Fact]
        public async Task UnchangedFile_NewWorkTerm_RaisesCardFactsAndVisibility()
        {
            await StartAsync();
            await ImportAsync();
            Terms = new WorkTermMatcher(new Dictionary<string, string>(StringComparer.Ordinal) { ["Contoso"] = "Acme" });
            var r = await ImportAsync();
            var kettle = Path.Combine(Personal, "kettle.md");
            var real = RealPaths.Resolve(kettle);
            Assert.Equal(_work,
                await ReadAsync(db => db.Cards.Where(c => c.RealPath == real).Select(c => c.OrgId).SingleAsync()));
            Assert.Equal(_work,
                await ReadAsync(db =>
                    db.Facts.Where(f => f.Text.Contains("Contoso") && f.ValidTo == null).Select(f => f.OrgId)
                        .SingleAsync()));
            Assert.Equal(_work, await ReadAsync(db => (from c in db.Cards
                                                       where c.RealPath == real
                                                       join v in db.CardVisibilities on c.Id equals v.CardId
                                                       where !v.IsRemoved
                                                       select v.OrgId).SingleAsync()));
            Assert.Equal(new Dictionary<string, int>(StringComparer.Ordinal) { ["Personal"] = 6, ["Acme"] = 2 }, r.CardsPerOrg);
            Assert.Equal(_work, (await _graph.NodeAsync(CardRef(kettle), None))!.OrgId);
            Assert.Equal(await File.ReadAllTextAsync(kettle, TestContext.Current.CancellationToken), await RenderFromDbAsync(real));
            var rows = await LogCountAsync();
            await ImportAsync();
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task Directory_TakesItsRootsOrg_CardsPerOrgCountsTheFinalOrg()
        {
            await StartAsync(new Dictionary<string, string>(StringComparer.Ordinal) { ["Contoso"] = "Acme" });
            if (!TryLink(Path.Combine(Personal, "a-vpn.md"), Path.Combine(Work, "vpn.md")))
                Assert.Skip("symbolic links cannot be created here");
            var r = await ImportAsync();
            var personal = await ReadAsync(db => db.Directories.SingleAsync(d => d.Path == Personal));
            Assert.Equal(_personal, personal.OrgId);
            Assert.Equal(_work,
                await ReadAsync(db => db.Directories.Where(d => d.Path == Work).Select(d => d.OrgId).SingleAsync()));
            Assert.All(await ReadAsync(db => db.IndexLines.Where(l => l.DirectoryId == personal.Id).ToListAsync()),
                l => Assert.Equal(l.Files.Contains("kettle.md", StringComparison.Ordinal) ? _work : _personal,
                    l.OrgId));
            var real = RealPaths.Resolve(Path.Combine(Personal, "kettle.md"));
            Assert.Equal(_work, await ReadAsync(db => (from c in db.Cards
                                                       where c.RealPath == real
                                                       join v in db.CardVisibilities on c.Id equals v.CardId
                                                       select v.OrgId).SingleAsync()));
            Assert.Equal(new Dictionary<string, int>(StringComparer.Ordinal) { ["Personal"] = 6, ["Acme"] = 2 }, r.CardsPerOrg);
        }

        [Fact]
        public async Task VanishedFile_VisibilityRemoved_CardGone_FactsRetired_BackAgain()
        {
            await StartAsync();
            await ImportAsync();
            var kettle = Path.Combine(Personal, "kettle.md");
            var real = RealPaths.Resolve(kettle);
            var node = CardRef(kettle);
            var bytes = await File.ReadAllBytesAsync(kettle, TestContext.Current.CancellationToken);
            File.Delete(kettle);

            Assert.Equal([real], (await Importer().VerifyAsync(Roots(), None)).GoneCards);
            var r = await ImportAsync();
            Assert.Equal([real], r.GoneCards);
            Assert.Equal(7, r.Cards);
            var cardId = await ReadAsync(db => db.Cards.Where(c => c.RealPath == real).Select(c => c.Id).SingleAsync());
            Assert.Equal(0,
                await ReadAsync(db => db.CardVisibilities.CountAsync(v => v.CardId == cardId && !v.IsRemoved)));
            var facts = await ReadAsync(db =>
                (from cf in db.CardFacts where cf.CardId == cardId join f in db.Facts on cf.FactId equals f.Id select f)
                .ToListAsync());
            Assert.Equal(3, facts.Count);
            Assert.All(facts, f => Assert.Equal((true, "card file gone"), (f.ValidTo is not null, f.RetireReason)));
            Assert.Empty(await _memory.SearchFactsAsync("descaled", OrgScope.PersonalOnly, 5, None));
            Assert.Null((await _graph.NodeAsync(node, None))!.Fingerprint);
            Assert.Empty(await _graph.NeighborsAsync(node, 1, [EdgeKinds.Holds, EdgeKinds.LinksTo], 20, None,
                WalkDirection.Out));
            var rows = await LogCountAsync();
            Assert.Empty((await ImportAsync()).GoneCards);
            Assert.Equal(rows, await LogCountAsync());

            await File.WriteAllBytesAsync(kettle, bytes, TestContext.Current.CancellationToken);
            r = await ImportAsync();
            Assert.Equal(8, r.Cards);
            Assert.Single(await _memory.SearchFactsAsync("descaled", OrgScope.PersonalOnly, 5, None));
            Assert.Equal(bytes, Encoding.UTF8.GetBytes(await RenderFromDbAsync(real)));
            await AssertGraphCompleteAsync();
        }

        [Fact]
        public async Task FactNamingACard_CitesTheResolvedCard()
        {
            await StartAsync();
            await ImportAsync();
            var commitStyle = Path.Combine(Personal, "commit-style.md");
            var edge = Assert.Single(await _graph.EdgesToAsync([CardRef(commitStyle)], EdgeKinds.Cites, None));
            Assert.Equal(("parser:fact-card-links", NodeKinds.Fact, Key(Path.Combine(Personal, "kettle.md"))),
                (edge.Origin, edge.From.Ref.Kind, edge.SourcePath));
            Assert.Equal(
                await ReadAsync(db =>
                    db.Cards.Where(c => c.Slug == "commit-style").Select(c => c.ContentHash).SingleAsync()),
                edge.FingerprintSeen);
            Assert.Single(await _graph.EdgesToAsync([new NodeRef(NodeKinds.CardRef, "dup")], EdgeKinds.Cites, None));
            Assert.Single(await _graph.EdgesToAsync([new NodeRef(NodeKinds.CardRef, "no-such-card")], EdgeKinds.Cites,
                None));
            Assert.Empty(await _graph.EdgesToAsync([new NodeRef(NodeKinds.CardRef, "commit-style")], EdgeKinds.Cites,
                None));
        }

        [Fact]
        public async Task RootWithARepository_CommitsAndRelativePathsCited()
        {
            await StartAsync();
            var repo = Directory.CreateDirectory(Path.Combine(_tree, "repo")).FullName;
            await File.WriteAllTextAsync(Path.Combine(Personal, "build.md"),
                CardText("build", "The fix is in commit abc1234 and touches src/app.cs."), TestContext.Current.CancellationToken);
            await ImportAsync(Only([
                new MemoryRoot(Personal, "Personal", "AA", RepoPath: repo), new MemoryRoot(Work, "Acme", "WW")
            ]));
            var repoKey = TextRefScan.NormalizePath(repo)!;
            var commit = Assert.Single(await _graph.EdgesToAsync([new NodeRef(NodeKinds.Commit, repoKey + "@abc1234")],
                EdgeKinds.Cites, None));
            Assert.Equal("parser:fact-commits", commit.Origin);
            Assert.Single(await _graph.EdgesToAsync([new NodeRef(NodeKinds.File, repoKey + "/src/app.cs")],
                EdgeKinds.Cites, None));
        }

        [Fact]
        public async Task CardKey_OneFormForNodesEdgesAndTheFingerprinter()
        {
            await StartAsync();
            await ImportAsync();
            var card = CardRef(Path.Combine(Personal, "kettle.md"));
            var edges = await _graph.NeighborsAsync(card, 1, [EdgeKinds.Holds, EdgeKinds.LinksTo], 50, None,
                WalkDirection.Out);
            Assert.Equal(6, edges.Count);
            Assert.All(edges, e => Assert.Equal(card.Key, e.SourcePath));
            Assert.Equal((await _graph.NodeAsync(card, None))!.Fingerprint,
                await new CardFingerprinter(_db.Reader).FingerprintAsync(card, None));
            Assert.Equal(card, MemoryImporter.CardNode(RealPaths.Resolve(Path.Combine(Personal, "kettle.md"))));
        }

        [Fact]
        public async Task UnreadableCards_Reported_RunGoesOn()
        {
            await StartAsync();
            await File.WriteAllBytesAsync(Path.Combine(Personal, "latin1.md"),
                [0x2D, 0x2D, 0x2D, 0x0A, 0x63, 0x61, 0x66, 0xE9, 0x0A], TestContext.Current.CancellationToken);
            var linked = TryLink(Path.Combine(Personal, "ghost.md"), Path.Combine(_tree, "nowhere.md"))
                         && TryLink(Path.Combine(Personal, "loop-a.md"), Path.Combine(Personal, "loop-b.md"))
                         && TryLink(Path.Combine(Personal, "loop-b.md"), Path.Combine(Personal, "loop-a.md"));
            var r = await ImportAsync();
            Assert.Equal(8, r.Cards);
            Assert.Empty(r.CoverageFailures);
            Assert.Contains(r.Unreadable,
                u => u.Path.EndsWith("latin1.md", StringComparison.Ordinal) &&
                     u.Reason.Contains("UTF-8", StringComparison.Ordinal));
            if (linked)
            {
                Assert.Contains(r.Unreadable, u => u.Path.EndsWith("ghost.md", StringComparison.Ordinal));
                Assert.Contains(r.Unreadable, u => u.Path.EndsWith("loop-a.md", StringComparison.Ordinal));
            }

            var verify = await Importer().VerifyAsync(Roots(), None);
            Assert.Contains(verify.Unreadable, u => u.Path.EndsWith("latin1.md", StringComparison.Ordinal));
        }

        [Fact]
        public async Task GraphWrites_BatchedPerOrganisation()
        {
            await StartAsync();
            var counting = new TestGraph(_graph);
            await Importer(counting).ImportAsync(Roots(), ChangeContext.Owner, None);
            Assert.InRange(counting.UpsertNodesCalls, 1, 2);
            await AssertGraphCompleteAsync();
        }

        [Fact]
        public async Task FactCitingAChangedCard_RecordsItsNewHash()
        {
            await StartAsync();
            var notes = Path.Combine(Personal, "notes.md");
            await File.WriteAllTextAsync(notes, CardText("notes", "Follow [[commit-style]] for subjects."), TestContext.Current.CancellationToken);
            await ImportAsync();
            var commitStyle = Path.Combine(Personal, "commit-style.md");
            var oldHash = await ReadAsync(db =>
                db.Cards.Where(c => c.Slug == "commit-style").Select(c => c.ContentHash).SingleAsync());
            await File.AppendAllTextAsync(commitStyle, "\nSign every commit.\n", TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(notes, CardText("notes", "Always follow [[commit-style]] for subjects."), TestContext.Current.CancellationToken);
            await ImportAsync();
            var newHash = await ReadAsync(db =>
                db.Cards.Where(c => c.Slug == "commit-style").Select(c => c.ContentHash).SingleAsync());
            var edges = await _graph.EdgesToAsync([CardRef(commitStyle)], EdgeKinds.Cites, None);
            Assert.Equal(newHash,
                Assert.Single(edges, e => string.Equals(e.SourcePath, Key(notes), StringComparison.Ordinal))
                    .FingerprintSeen);
            Assert.Equal(oldHash,
                Assert.Single(edges, e => string.Equals(e.SourcePath, Key(Path.Combine(Personal, "kettle.md")), StringComparison.Ordinal))
                    .FingerprintSeen);
        }
    }
}
