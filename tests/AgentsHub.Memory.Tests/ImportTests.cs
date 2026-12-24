using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Memory.Tests.Fixtures;
using AgentsHub.Paths;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

/// <summary>The memory import over the invented tree <c>Fixtures/tree</c>, copied to a temp directory so a test may add a link or change a file.</summary>
public abstract partial class ImportTests : IAsyncDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly string _tree = Directory.CreateTempSubdirectory("aghub-import-").FullName;
    private TempHubDb _db = null!;
    private GraphService _graph = null!;
    private MemoryService _memory = null!;
    private long _personal, _work;
    private UbtService _ubt = null!;

    private string Personal => Path.Combine(_tree, "personal", "memory");
    private string Work => Path.Combine(_tree, "work", "memory");

    private WorkTermMatcher Terms { get; set; } = WorkTermMatcher.None;

    public async ValueTask DisposeAsync()
    {
        if (_db is not null)
            await _db.DisposeAsync();
        TempDirs.DeleteTree(_tree);
        GC.SuppressFinalize(this);
    }

    private async Task StartAsync(IReadOnlyDictionary<string, string>? terms = null)
    {
        Copy(Path.Combine(FixtureFiles.Directory, "tree"), _tree);
        _db = await TempHubDb.CreateAsync(MemoryTestHost.WithGraph, null, MemoryTestHost.Derived);
        _ubt = new UbtService(_db.Writer, _db.Reader, _db.Time);
        _graph = new GraphService(_db.Writer, _db.Reader, _ubt);
        _memory = new MemoryService(_db.Writer, _db.Reader, _ubt, WorkTermMatcher.None, time: _db.Time);
        _personal = await _ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, None);
        _work = await _ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, None);
        await _ubt.CreateProjectAsync(_personal, "AA", "Home", ChangeContext.Owner, None);
        await _ubt.CreateProjectAsync(_work, "WW", "Work", ChangeContext.Owner, None);
        Terms = terms is null ? WorkTermMatcher.None : new WorkTermMatcher(terms);
    }

    private MemoryImporter Importer(IFactCutter? cutter = null)
    {
        return Importer(_graph, cutter);
    }

    private MemoryImporter Importer(IGraphService graph, IFactCutter? cutter = null)
    {
        return new MemoryImporter(_db.Writer, _db.Reader, _ubt, graph, Terms,
            [new TaskIdParser(), new PathParser(), new CommitParser(), new CardLinkParser()], cutter);
    }

    private MemoryImportOptions Roots(bool dryRun = false)
    {
        return Only([new MemoryRoot(Personal, "Personal", "AA"), new MemoryRoot(Work, "Acme", "WW")], dryRun);
    }

    private static MemoryImportOptions Only(IReadOnlyList<MemoryRoot> roots, bool dryRun = false)
    {
        return new MemoryImportOptions(roots, dryRun) { Configured = roots };
    }

    private Task<MemoryImportReport> ImportAsync(bool dryRun = false, IFactCutter? cutter = null)
    {
        return Importer(cutter).ImportAsync(Roots(dryRun), ChangeContext.Owner, None);
    }

    private static void Copy(string from, string to)
    {
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
    }

    private Task<T> ReadAsync<T>(Func<MemoryDbContext, Task<T>> read)
    {
        return _db.Reader.ReadAsync<MemoryDbContext, T>((db, _) => read(db), None);
    }

    private async Task<string> RenderFromDbAsync(string realPath)
    {
        return await ReadAsync(async db =>
        {
            var card = await db.Cards.SingleAsync(c => c.RealPath == realPath);
            var live = await (from cf in db.CardFacts
                              where cf.CardId == card.Id && !cf.IsRemoved
                              join f in db.Facts on cf.FactId equals f.Id
                              select new { cf, f })
                .ToListAsync();
            return StoredCards.Render(card, [.. live.Select(x => (x.cf, x.f))]);
        });
    }

    private bool TryLinkShared()
    {
        try
        {
            File.CreateSymbolicLink(Path.Combine(Work, "shared.md"), Path.Combine(Personal, "shared.md"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string Snapshot()
    {
        return string.Join('\n', Directory.GetFiles(_tree, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(f =>
                $"{f} {Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(f)))} {File.GetLastWriteTimeUtc(f).Ticks}"));
    }

    private sealed class LosingCutter : IFactCutter
    {
        public CutCard Cut(CardDocument document)
        {
            var good = new FactCutter().Cut(document);
            if (!document.Lines.Any(l => l.Contains("Contoso", StringComparison.Ordinal)))
                return good;
            var segments = good.Segments.Take(good.Segments.Count - 1).ToList();
            return good with
            {
                Segments = segments,
                Coverage = new CoverageReport(good.Coverage.Uses, [])
            };
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class TreeImport : ImportTests
    {
        [Fact]
        public async Task Import_CountsMatchTree()
        {
            await StartAsync();
            var r = await ImportAsync();
            Assert.False(r.DryRun);
            Assert.Equal((2, 1), (r.Directories, r.DirectoriesWithoutIndex)); // the work directory has no MEMORY.md
            Assert.Equal(8, r.Cards);
            Assert.Equal(1, r.ArchivedCards);
            Assert.Equal(14, r.Facts);
            Assert.Equal(1, r.FactsClosed);
            Assert.Empty(r.CoverageFailures);
            Assert.Empty(r.RoundTripFailures);
            Assert.Equal(new Dictionary<string, int> { ["Personal"] = 7, ["Acme"] = 1 }, r.CardsPerOrg);
            Assert.Equal(8, await ReadAsync(db => db.Cards.CountAsync()));
        }

        [Fact]
        public async Task LostLine_CardNotImported_ReportNamesLines()
        {
            await StartAsync();
            var r = await ImportAsync(cutter: new LosingCutter());
            var failure = Assert.Single(r.CoverageFailures);
            Assert.EndsWith("kettle.md", failure.RealPath, StringComparison.Ordinal);
            Assert.Equal([12], failure.LostLines);
            Assert.Equal(0, await ReadAsync(db => db.Cards.CountAsync(c => c.RealPath.EndsWith("kettle.md"))));
            Assert.Equal(7, r.Cards);
        }

        [Fact]
        public async Task ReimportUnchanged_WritesNothing()
        {
            await StartAsync();
            var first = await ImportAsync();
            var rows = (await _db.LogAsync()).Count;
            var counts = await ReadAsync(async db => (await db.Facts.CountAsync(), await db.CardFacts.CountAsync(),
                await db.CardVisibilities.CountAsync()));
            var second = await ImportAsync();
            Assert.Equal(rows, (await _db.LogAsync()).Count);
            Assert.Equal(counts,
                await ReadAsync(async db => (await db.Facts.CountAsync(), await db.CardFacts.CountAsync(),
                    await db.CardVisibilities.CountAsync())));
            Assert.Equal((first.Cards, first.Facts, first.Merged.Count),
                (second.Cards, second.Facts, second.Merged.Count));
        }

        [Fact]
        public async Task ChangedCard_ReplacesItsFacts()
        {
            await StartAsync();
            await ImportAsync();
            File.AppendAllText(Path.Combine(Personal, "shared.md"), "\nA new line.\n");
            await ImportAsync();
            var live = await ReadAsync(db => (from c in db.Cards
                                              where c.Slug == "shared"
                                              join cf in db.CardFacts on c.Id equals cf.CardId
                                              where !cf.IsRemoved
                                              join f in db.Facts on cf.FactId equals f.Id
                                              select f.Text).ToListAsync());
            Assert.Equal(["The shared drive is mapped as S.", "A new line."], live);
            Assert.Equal(File.ReadAllText(Path.Combine(Personal, "shared.md")),
                await RenderFromDbAsync(RealPaths.Resolve(Path.Combine(Personal, "shared.md"))));
        }

        [Fact]
        public async Task BareHowToApplyLine_NoEmptyFact_CardRoundTrips()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "bare-how.md");
            File.WriteAllText(path,
                "---\nname: bare-how\ndescription: d\nmetadata:\n  type: feedback\n---\n\n## Rule\n\n**Why:** r.\n\n**How to apply:**\n- a\n- b\n");
            var r = await ImportAsync();
            Assert.Empty(r.CoverageFailures);
            Assert.Empty(r.RoundTripFailures);
            var real = RealPaths.Resolve(path);
            var texts = await ReadAsync(db => (from c in db.Cards
                                               where c.RealPath == real
                                               join cf in db.CardFacts on c.Id equals cf.CardId
                                               where !cf.IsRemoved
                                               join f in db.Facts on cf.FactId equals f.Id
                                               orderby cf.Ordinal
                                               select f.Text).ToListAsync());
            Assert.Equal(["r.", "a", "b"], texts);
            Assert.False(await ReadAsync(db => db.Facts.AnyAsync(f => f.Text.Trim() == "")));
            Assert.Equal(File.ReadAllText(path), await RenderFromDbAsync(real));
        }

        [Fact]
        public async Task Junction_OneCardTwoDirectories()
        {
            await StartAsync();
            if (!TryLinkShared())
                Assert.Skip("symbolic links cannot be created here");
            var r = await ImportAsync();
            Assert.Equal((8, 1), (r.Cards, r.SeenThroughJunctions));
            var visibilities = await ReadAsync(db => (from c in db.Cards
                                                      where c.Slug == "shared"
                                                      join v in db.CardVisibilities on c.Id equals v.CardId
                                                      select v.DirectoryId).CountAsync());
            Assert.Equal(2, visibilities);
        }

        [Fact]
        public async Task PersonalAndWorkRoot_SameFile_IsWork()
        {
            await StartAsync();
            if (!TryLinkShared())
                Assert.Skip("symbolic links cannot be created here");
            await ImportAsync();
            var org = await ReadAsync(db => db.Cards.Where(c => c.Slug == "shared").Select(c => c.OrgId).SingleAsync());
            Assert.Equal(_work, org);
            Assert.Equal(_work, await ReadAsync(db => (from c in db.Cards
                                                       where c.Slug == "shared"
                                                       join cf in db.CardFacts on c.Id equals cf.CardId
                                                       join f in db.Facts on cf.FactId equals f.Id
                                                       select f.OrgId).SingleAsync()));
        }

        [Fact]
        public async Task Junction_CardVisibleToBothProjects()
        {
            await StartAsync();
            if (!TryLinkShared())
                Assert.Skip("symbolic links cannot be created here");
            await ImportAsync();
            var projects = await _ubt.ProjectsAsync(None);
            foreach (var p in projects)
                Assert.Single(await _memory.SearchFactsAsync("shared drive", OrgScope.Project(p.Id), 5, None));
        }

        [Fact]
        public async Task Archived_FactsClosed()
        {
            await StartAsync();
            await ImportAsync();
            var archived = await ReadAsync(db => (from c in db.Cards
                                                  where c.IsArchived
                                                  join cf in db.CardFacts on c.Id equals cf.CardId
                                                  join f in db.Facts on cf.FactId equals f.Id
                                                  select f).ToListAsync());
            var fact = Assert.Single(archived);
            var written = new DateTimeOffset(File.GetLastWriteTimeUtc(Path.Combine(Personal, "archive", "old-rule.md")),
                TimeSpan.Zero);
            Assert.Equal(written.ToUnixTimeMilliseconds(), fact.ValidTo!.Value.ToUnixTimeMilliseconds());
        }

        [Fact]
        public async Task EqualFacts_SameOrg_Merged_ShownInBoth()
        {
            await StartAsync();
            var r = await ImportAsync();
            var merged = Assert.Single(r.Merged);
            Assert.Equal(2, merged.Count);
            Assert.Equal(["commit-style.md", "unlisted.md"], merged.Cards.Select(Path.GetFileName));
            var shown = await ReadAsync(db => (from f in db.Facts
                                               where f.NormalizedHash == merged.NormalizedHash && f.ValidTo == null && f.OrgId == _personal
                                               join cf in db.CardFacts on f.Id equals cf.FactId
                                               select new { f.Id, cf.TextVariant }).ToListAsync());
            Assert.Single(shown.Select(x => x.Id).Distinct());
            Assert.Contains(shown, x => x.TextVariant == "never amend a pushed commit");
        }

        [Fact]
        public async Task MergedFact_EachCardRoundTripsByteIdentical()
        {
            await StartAsync();
            await ImportAsync();
            foreach (var name in new[] { "commit-style.md", "unlisted.md", "kettle.md", "shared.md" })
            {
                var path = Path.Combine(Personal, name);
                Assert.Equal(File.ReadAllText(path), await RenderFromDbAsync(RealPaths.Resolve(path)));
            }

            Assert.Equal(File.ReadAllText(Path.Combine(Work, "vpn.md")),
                await RenderFromDbAsync(RealPaths.Resolve(Path.Combine(Work, "vpn.md"))));
        }

        [Fact]
        public async Task EqualTextAcrossOrgs_NotMerged()
        {
            await StartAsync();
            await ImportAsync();
            var orgs = await ReadAsync(db =>
                db.Facts.Where(f => f.Text == "Never amend a pushed commit." && f.ValidTo == null).Select(f => f.OrgId)
                    .ToListAsync());
            Assert.Equal([_personal, _work], orgs.Order());
        }

        [Fact]
        public async Task ArchivedFact_NeverMergedIntoLive()
        {
            await StartAsync();
            await ImportAsync();
            var personal = await ReadAsync(db => db.Facts
                .Where(f => f.Text == "Never amend a pushed commit." && f.OrgId == _personal)
                .Select(f => f.ValidTo != null).ToListAsync());
            Assert.Equal([false, true], personal.Order());
        }

        [Fact]
        public async Task WorkTerm_MakesFactWorkClass()
        {
            await StartAsync(new Dictionary<string, string> { ["Contoso"] = "Acme" });
            await ImportAsync();
            var fact = await ReadAsync(db => db.Facts.SingleAsync(f => f.Text.Contains("Contoso")));
            Assert.Equal(_work, fact.OrgId);
            Assert.Equal(_work,
                await ReadAsync(db => db.Cards.Where(c => c.Slug == "kettle").Select(c => c.OrgId).SingleAsync()));
        }

        [Fact]
        public async Task DryRun_WritesNothing_SameReport()
        {
            await StartAsync();
            var rows = (await _db.LogAsync()).Count;
            var dry = await ImportAsync(true);
            Assert.True(dry.DryRun);
            Assert.Equal(rows, (await _db.LogAsync()).Count);
            Assert.Equal(0, await ReadAsync(db => db.Cards.CountAsync()));
            var real = await ImportAsync();
            Assert.Equal(JsonSerializer.Serialize(dry with { DryRun = false }), JsonSerializer.Serialize(real));
        }

        [Fact]
        public async Task SourceFiles_NeverWritten()
        {
            await StartAsync();
            var before = Snapshot();
            await ImportAsync();
            await ImportAsync(true);
            await Importer().VerifyAsync(Roots(), None);
            Assert.Equal(before, Snapshot());
        }

        [Fact]
        public async Task Untyped_CardListed_FactsReference()
        {
            await StartAsync();
            var r = await ImportAsync();
            Assert.Equal(["shared.md"], r.UntypedCards.Select(Path.GetFileName));
            Assert.Equal(FactType.Reference,
                await ReadAsync(db =>
                    db.Facts.Where(f => f.Text.StartsWith("The shared drive")).Select(f => f.Type).SingleAsync()));
        }

        [Fact]
        public async Task FactCitations_WrittenWithCurrentFingerprint()
        {
            await StartAsync();
            var cited = Path.Combine(_tree, "cited.cs");
            File.WriteAllText(cited, "class C {}");
            File.AppendAllText(Path.Combine(Personal, "shared.md"), $"\nThe config lives in {cited}.\n");
            var key = TextRefScan.NormalizePath(cited)!;
            await _graph.UpsertNodesAsync(_personal, [new NodeDraft(new NodeRef(NodeKinds.File, key), "cited.cs")],
                ChangeContext.Hub, None);
            await _graph.SetFingerprintAsync(new NodeRef(NodeKinds.File, key), "v1", ChangeContext.Hub, None);
            await ImportAsync();
            var edge = Assert.Single(await _graph.EdgesToAsync([new NodeRef(NodeKinds.File, key)], EdgeKinds.Cites,
                None));
            Assert.Equal(("v1", NodeKinds.Fact), (edge.FingerprintSeen, edge.From.Ref.Kind));
            // its own origin, so the Indexer's "paths" edges of the card file never replace it
            Assert.Equal(("parser:fact-paths", Key(Path.Combine(Personal, "shared.md"))),
                (edge.Origin, edge.SourcePath));
        }

        [Fact]
        public async Task Verify_SaysNothing_WhenTheHubMatchesTheFiles()
        {
            await StartAsync();
            await ImportAsync();
            var verify = await Importer().VerifyAsync(Roots(), None);
            Assert.Empty(verify.RoundTripFailures);
            File.AppendAllText(Path.Combine(Personal, "shared.md"), "\nChanged.\n");
            Assert.Contains((await Importer().VerifyAsync(Roots(), None)).RoundTripFailures,
                f => f.Contains("changed since the import", StringComparison.Ordinal));
        }

        [Fact]
        public async Task UnknownOrgProjectOrAFileAsRoot_Refused_AbsentRootReported()
        {
            await StartAsync();
            // a root that is not there in this run is reported, never refused or emptied (the drive may be back tomorrow)
            var absent = await Importer()
                .ImportAsync(Only([new MemoryRoot(Path.Combine(_tree, "none"), "Personal", null)]), ChangeContext.Owner,
                    None);
            Assert.Equal((0, Path.Combine(_tree, "none")), (absent.Directories, Assert.Single(absent.Unreadable).Path));
            await Assert.ThrowsAsync<RefusedException>(() =>
                Importer().ImportAsync(Only([new MemoryRoot(Path.Combine(Personal, "kettle.md"), "Personal", null)]),
                    ChangeContext.Owner, None));
            await Assert.ThrowsAsync<RefusedException>(() =>
                Importer().ImportAsync(Only([new MemoryRoot(Path.Combine(_tree, "none"), "Nobody", null)]),
                    ChangeContext.Owner, None));
            await Assert.ThrowsAsync<RefusedException>(() =>
                Importer().ImportAsync(Only([new MemoryRoot(Personal, "Nobody", null)]), ChangeContext.Owner, None));
            await Assert.ThrowsAsync<RefusedException>(() =>
                Importer().ImportAsync(Only([new MemoryRoot(Personal, "Personal", "ZZ")]), ChangeContext.Owner, None));
        }

        [Fact]
        public async Task Report_DanglingAmbiguousUnindexedLong()
        {
            await StartAsync();
            var r = await ImportAsync();
            Assert.Equal(["kettle:no-such-card", "vpn:kettle"],
                r.Dangling.Select(d => $"{Path.GetFileNameWithoutExtension(d.FromCard)}:{d.Slug}")
                    .Order(StringComparer.Ordinal));
            var ambiguous = Assert.Single(r.Ambiguous);
            Assert.Equal("dup", ambiguous.Slug);
            Assert.Equal(2, ambiguous.Candidates.Count);
            Assert.Equal(["more/dup.md", "notes/dup.md", "unlisted.md"], r.Unindexed
                .Where(u => u.Directory.EndsWith("memory", StringComparison.Ordinal) &&
                            u.Directory.Contains("personal", StringComparison.Ordinal))
                .Select(u => u.File).Order(StringComparer.Ordinal));
            Assert.Contains(r.Unindexed,
                u => u.File == "vpn.md");
            Assert.Single(r.LongFacts, l => l.EndsWith("unlisted.md:11", StringComparison.Ordinal));
            var unresolved = await _graph.NodeAsync(new NodeRef(NodeKinds.CardRef, "no-such-card"), None);
            Assert.True(unresolved!.IsUnresolved);
            var resolved = await _graph.NeighborsAsync(CardRef(Path.Combine(Personal, "kettle.md")), 1,
                [EdgeKinds.LinksTo], 10, None, WalkDirection.Out);
            Assert.Contains(resolved,
                n => n.Node.Ref.Kind == NodeKinds.Card &&
                     n.Node.Ref.Key.EndsWith("commit-style.md", StringComparison.Ordinal));
        }
    }
}