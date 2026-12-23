using System.Text;
using System.Text.Json;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Tests.Fixtures;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    public sealed partial class Runs
    {
        [Fact]
        public async Task OneFileTwiceInOneDirectory_FirstNameKept_NoWrites()
        {
            await StartAsync();
            if (!TryLink(Path.Combine(Personal, "zz-kettle.md"), Path.Combine(Personal, "kettle.md")))
                Assert.Skip("symbolic links cannot be created here");
            var r = await ImportAsync();
            Assert.Equal((8, 1), (r.Cards, r.SeenThroughJunctions));
            var real = RealPaths.Resolve(Path.Combine(Personal, "kettle.md"));
            Assert.Equal(["kettle.md"], await ReadAsync(db => (from c in db.Cards
                                                               where c.RealPath == real
                                                               join v in db.CardVisibilities on c.Id equals v.CardId
                                                               where !v.IsRemoved
                                                               select v.FileName).ToListAsync()));
            var rows = await LogCountAsync();
            await ImportAsync();
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task Archived_ValidFromNotAfterValidTo_ReimportGivesARetireReason()
        {
            await StartAsync();
            var old = Path.Combine(Personal, "archive", "old-rule.md");
            File.SetLastWriteTimeUtc(old, new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc));
            await ImportAsync();
            var fact = await ReadAsync(db => db.Facts.SingleAsync(f =>
                f.Text == "Never amend a pushed commit." && f.OrgId == _personal && f.ValidTo != null));
            Assert.True(fact.ValidFrom <= fact.ValidTo, $"{fact.ValidFrom} > {fact.ValidTo}");
            Assert.Equal(new DateTimeOffset(2020, 1, 2, 0, 0, 0, TimeSpan.Zero), fact.ValidTo);

            await File.WriteAllTextAsync(old,
                (await File.ReadAllTextAsync(old, TestContext.Current.CancellationToken)).Replace("Never amend", "Do not amend", StringComparison.Ordinal), TestContext.Current.CancellationToken);
            await ImportAsync();
            Assert.Equal("superseded",
                await ReadAsync(db => db.Facts.Where(f => f.Id == fact.Id).Select(f => f.RetireReason).SingleAsync()));
            var now = await ReadAsync(db => db.Facts.SingleAsync(f => f.Text == "Do not amend a pushed commit."));
            Assert.Equal(fact.Id, now.SupersedesId);
            Assert.Equal((true, (string?)null), (now.ValidTo is not null, now.RetireReason));
            Assert.True(now.ValidFrom <= now.ValidTo);
        }

        [Fact]
        public async Task CoverageFailureThroughTwoRoots_ListedOnce()
        {
            await StartAsync();
            if (!TryLink(Path.Combine(Work, "kettle.md"), Path.Combine(Personal, "kettle.md")))
                Assert.Skip("symbolic links cannot be created here");
            var r = await ImportAsync(cutter: new LosingCutter());
            Assert.Single(r.CoverageFailures);
            Assert.Equal((7, 1), (r.Cards, r.SeenThroughJunctions));
        }

        [Fact]
        public async Task EmptyRoots_GetTheirDirectoryRow()
        {
            await StartAsync();
            var empty = Directory.CreateDirectory(Path.Combine(_tree, "empty", "memory")).FullName;
            var indexOnly = Directory.CreateDirectory(Path.Combine(_tree, "index-only", "memory")).FullName;
            await File.WriteAllTextAsync(Path.Combine(indexOnly, "MEMORY.md"),
                "# Memory\n\n- [Later](later.md) - a card not written yet\n", TestContext.Current.CancellationToken);
            var projects = (await _ubt.ProjectsAsync(None)).ToDictionary(p => p.Key, p => p.Id, StringComparer.Ordinal);
            var roots = Only([
                .. Roots().Roots, new MemoryRoot(empty, "Acme", "WW"),
                new MemoryRoot(indexOnly + Path.DirectorySeparatorChar, "Personal", "AA")
            ]);
            var r = await ImportAsync(roots);
            Assert.Equal((4, 2), (r.Directories, r.DirectoriesWithoutIndex));
            var dirs = await ReadAsync(db => db.Directories.ToListAsync());
            Assert.Contains(dirs,
                d => string.Equals(d.Path, empty, StringComparison.Ordinal) && d.ProjectId == projects["WW"] && d.OrgId == _work && !d.HasIndex);
            var io = Assert.Single(dirs, d => string.Equals(d.Path, indexOnly, StringComparison.Ordinal));
            Assert.Equal((true, projects["AA"]), (io.HasIndex, io.ProjectId));
            Assert.Equal(3,
                await ReadAsync(db => db.IndexLines.CountAsync(l => l.DirectoryId == io.Id && !l.IsRemoved)));
            var rows = await LogCountAsync();
            await ImportAsync(roots);
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task IndexFiles_NeverCards()
        {
            await StartAsync();
            await File.WriteAllTextAsync(Path.Combine(Personal, "notes", "MEMORY.md"), "# Notes\n\n- [Dup](dup.md)\n", TestContext.Current.CancellationToken);
            var lower = Directory.CreateDirectory(Path.Combine(_tree, "lower", "memory")).FullName;
            await File.WriteAllTextAsync(Path.Combine(lower, "memory.md"), "# Memory\n\n- [A](a.md)\n", TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(lower, "a.md"), CardText("a", "A card."), TestContext.Current.CancellationToken);
            var caseInsensitive = File.Exists(Path.Combine(lower, "MEMORY.md"));
            var r = await ImportAsync(Only([.. Roots().Roots, new MemoryRoot(lower, "Personal", null)]));
            // a lower-case memory.md is the index only where the file system ignores case; elsewhere it is a card
            Assert.Equal(caseInsensitive ? 9 : 10, r.Cards);
            Assert.Equal(caseInsensitive ? 1 : 2, r.DirectoriesWithoutIndex);
            Assert.False(await ReadAsync(db =>
                db.Cards.AnyAsync(c => c.RealPath.EndsWith("MEMORY.md") && c.RealPath.Contains("notes"))));
        }

        [Fact]
        public async Task CrlfBomNoFinalNewline_RenderedFromTheDatabaseByteIdentical()
        {
            await StartAsync();
            var root = Directory.CreateDirectory(Path.Combine(_tree, "fixtures", "memory")).FullName;
            foreach (var name in new[] { "plain-crlf.md", "bom.md", "no-final-newline.md", "mixed-endings.md" })
                File.Copy(Path.Combine(FixtureFiles.Directory, name), Path.Combine(root, name));
            var r = await ImportAsync(Only([new MemoryRoot(root, "Personal", null)]));
            foreach (var name in new[] { "plain-crlf.md", "bom.md", "no-final-newline.md" })
            {
                var path = Path.Combine(root, name);
                Assert.Equal(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken),
                    Encoding.UTF8.GetBytes(await RenderFromDbAsync(RealPaths.Resolve(path))));
            }

            // the one byte the renderer cannot reproduce is reported twice: by the re-cut and by the rendering from the hub
            Assert.Equal(2, r.RoundTripFailures.Count(f => f.Contains("mixed-endings.md", StringComparison.Ordinal)));
            Assert.Contains(r.RoundTripFailures,
                f => f.Contains("mixed-endings.md", StringComparison.Ordinal) &&
                     f.Contains("from the hub", StringComparison.Ordinal));
        }

        [Fact]
        public async Task ChangedCard_WritesItsCardRowOnce()
        {
            await StartAsync();
            await ImportAsync();
            Assert.Equal(8, (await _db.LogAsync()).Count(r => string.Equals(r.Entity, "card", StringComparison.Ordinal)));
            await File.AppendAllTextAsync(Path.Combine(Personal, "shared.md"), "\nA new line.\n", TestContext.Current.CancellationToken);
            await ImportAsync();
            Assert.Equal(9, (await _db.LogAsync()).Count(r => string.Equals(r.Entity, "card", StringComparison.Ordinal)));
        }

        [Fact]
        public async Task Merged_NamesTheCardsThatHoldTheFact()
        {
            await StartAsync();
            await ImportAsync();
            var commitStyle = Path.Combine(Personal, "commit-style.md");
            await File.WriteAllTextAsync(commitStyle,
                (await File.ReadAllTextAsync(commitStyle, TestContext.Current.CancellationToken))
                    .Replace("Never amend a pushed commit.\n**Why:** others hold the old history.\n\n", "",
                        StringComparison.Ordinal), TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(Personal, "third.md"),
                CardText("third", "Never amend a pushed commit.\n**Why:** others hold the old history.", "feedback"), TestContext.Current.CancellationToken);
            var r = await ImportAsync();
            var merged = Assert.Single(r.Merged);
            Assert.Equal(["third.md", "unlisted.md"], merged.Cards.Select(Path.GetFileName), StringComparer.Ordinal);
            Assert.Equal(2, merged.Count);
        }

        [Fact]
        public async Task TwoRootsInBothOrders_FileChangedBetween()
        {
            await StartAsync();
            if (!TryLink(Path.Combine(Work, "shared.md"), Path.Combine(Personal, "shared.md")))
                Assert.Skip("symbolic links cannot be created here");
            await ImportAsync();
            await File.AppendAllTextAsync(Path.Combine(Personal, "shared.md"), "\nThe drive is backed up nightly.\n", TestContext.Current.CancellationToken);
            var reversed = Only([new MemoryRoot(Work, "Acme", "WW"), new MemoryRoot(Personal, "Personal", "AA")]);
            var r = await ImportAsync(reversed);
            Assert.Equal((8, 1), (r.Cards, r.SeenThroughJunctions));
            var real = RealPaths.Resolve(Path.Combine(Personal, "shared.md"));
            var card = await ReadAsync(db => db.Cards.SingleAsync(c => c.RealPath == real));
            Assert.Equal(_work, card.OrgId);
            Assert.Equal(2,
                await ReadAsync(db => db.CardVisibilities.CountAsync(v => v.CardId == card.Id && !v.IsRemoved)));
            Assert.Equal(["The shared drive is mapped as S.", "The drive is backed up nightly."],
                await ReadAsync(db => (from cf in db.CardFacts
                                       where cf.CardId == card.Id && !cf.IsRemoved
                                       orderby cf.Ordinal
                                       join f in db.Facts on cf.FactId equals f.Id
                                       select f.Text).ToListAsync()));
            var rows = await LogCountAsync();
            await ImportAsync();
            await ImportAsync(reversed);
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task RootNotConfiguredYet_AddedLater_RaisesTheSharedCard()
        {
            await StartAsync();
            if (!TryLink(Path.Combine(Work, "shared.md"), Path.Combine(Personal, "shared.md")))
                Assert.Skip("symbolic links cannot be created here");
            // the machine config holds the personal root alone, so nothing says the file is work yet (a configured root left out of the run is a different case)
            await ImportAsync(Only([new MemoryRoot(Personal, "Personal", "AA")]));
            var real = RealPaths.Resolve(Path.Combine(Personal, "shared.md"));
            Assert.Equal(_personal,
                await ReadAsync(db => db.Cards.Where(c => c.RealPath == real).Select(c => c.OrgId).SingleAsync()));
            var r = await ImportAsync();
            Assert.Equal((2, 8), (r.Directories, r.Cards));
            Assert.Equal(_work,
                await ReadAsync(db => db.Cards.Where(c => c.RealPath == real).Select(c => c.OrgId).SingleAsync()));
            Assert.Equal(_work, await ReadAsync(db => (from c in db.Cards
                                                       where c.RealPath == real
                                                       join cf in db.CardFacts on c.Id equals cf.CardId
                                                       where !cf.IsRemoved
                                                       join f in db.Facts on cf.FactId equals f.Id
                                                       select f.OrgId).SingleAsync()));
            Assert.Equal(2, await ReadAsync(db => (from c in db.Cards
                                                   where c.RealPath == real
                                                   join v in db.CardVisibilities on c.Id equals v.CardId
                                                   where !v.IsRemoved
                                                   select v).CountAsync()));
        }

        [Fact]
        public async Task DryRunAfterARealImport_ChangedFile_WritesNothing_SameReport()
        {
            await StartAsync();
            await ImportAsync();
            await File.AppendAllTextAsync(Path.Combine(Personal, "kettle.md"), "\nThe kettle holds 1.7 litres.\n", TestContext.Current.CancellationToken);
            var rows = await LogCountAsync();
            var dry = await ImportAsync(true);
            Assert.Equal(rows, await LogCountAsync());
            Assert.False(await ReadAsync(db => db.Facts.AnyAsync(f => f.Text.Contains("1.7 litres"))));
            var real = await ImportAsync();
            Assert.Equal(JsonSerializer.Serialize(dry with { DryRun = false }), JsonSerializer.Serialize(real));
            Assert.True(
                await ReadAsync(db => db.Facts.AnyAsync(f => f.Text.Contains("1.7 litres") && f.ValidTo == null)));
        }

        [Fact]
        public async Task ReimportWithAJunction_WritesNothing()
        {
            await StartAsync();
            if (!TryLink(Path.Combine(Work, "shared.md"), Path.Combine(Personal, "shared.md")))
                Assert.Skip("symbolic links cannot be created here");
            await ImportAsync();
            var rows = await LogCountAsync();
            var r = await ImportAsync();
            Assert.Equal(rows, await LogCountAsync());
            Assert.Equal(1, r.SeenThroughJunctions);
        }

        [Fact]
        public async Task DirectoryLinks_LinkedRootAndLinkedNestedDirectory()
        {
            await StartAsync();
            var linkedRoot = Path.Combine(_tree, "linked-work");
            var elsewhere = Directory.CreateDirectory(Path.Combine(_tree, "elsewhere")).FullName;
            await File.WriteAllTextAsync(Path.Combine(elsewhere, "far.md"), CardText("far", "A card in a linked directory."), TestContext.Current.CancellationToken);
            if (!TryLink(linkedRoot, Work, true) || !TryLink(Path.Combine(Personal, "linked"), elsewhere, true))
                Assert.Skip("directory links cannot be created here");
            TryLink(Path.Combine(Personal, "loop"), Personal,
                true);
            var r = await ImportAsync(Only([
                new MemoryRoot(Personal, "Personal", "AA"), new MemoryRoot(linkedRoot, "Acme", "WW")
            ]));
            Assert.Equal(9, r.Cards);
            Assert.Empty(r.Unreadable);
            var linked = await ReadAsync(db => db.Directories.SingleAsync(d => d.Path == linkedRoot));
            Assert.Equal(RealPaths.Resolve(Work), linked.RealPath);
            Assert.True(await ReadAsync(db =>
                db.Cards.AnyAsync(c => c.RealPath == RealPaths.Resolve(Path.Combine(Work, "vpn.md")))));
            var far = RealPaths.Resolve(Path.Combine(elsewhere, "far.md"));
            Assert.Equal(["linked/far.md"], await ReadAsync(db => (from c in db.Cards
                                                                   where c.RealPath == far
                                                                   join v in db.CardVisibilities on c.Id equals v.CardId
                                                                   select v.FileName).ToListAsync()));
        }

        [Fact]
        public async Task Verify_ReportsCoverageVisibilityGoneAndUnreadable_NeverThrows()
        {
            await StartAsync();
            await ImportAsync();
            Assert.Empty((await Importer().VerifyAsync(Roots(), None)).RoundTripFailures);
            Assert.Single((await Importer(new LosingCutter()).VerifyAsync(Roots(), None)).CoverageFailures,
                f => f.RealPath.EndsWith("kettle.md", StringComparison.Ordinal));
            File.Delete(Path.Combine(Personal, "shared.md"));
            var links = TryLink(Path.Combine(Personal, "a-vpn.md"), Path.Combine(Work, "vpn.md"))
                        && TryLink(Path.Combine(Personal, "ghost.md"), Path.Combine(_tree, "nowhere.md"));
            var v = await Importer().VerifyAsync(Roots(), None);
            Assert.Single(v.GoneCards, g => g.EndsWith("shared.md", StringComparison.Ordinal));
            if (links)
            {
                Assert.Contains(v.RoundTripFailures,
                    f => f.Contains("vpn.md", StringComparison.Ordinal) &&
                         f.Contains("not shown", StringComparison.Ordinal));
                Assert.Contains(v.Unreadable, u => u.Path.EndsWith("ghost.md", StringComparison.Ordinal));
            }
        }

        [Fact]
        public void BodyPlan_EnumsStoredAsNames_OldNumericPlansStillRead()
        {
            var cut = new FactCutter().Cut(
                new CardParser().Parse(new CardSource("x.md", "# Title\n\nA fact.\n", false)));
            var json = StoredCards.Serialize(cut);
            Assert.Contains("\"Literal\"", json, StringComparison.Ordinal);
            Assert.Contains("\"Paragraph\"", json, StringComparison.Ordinal);
            var old = StoredCards.Deserialize(
                """{"Segments":[{"Kind":0,"Fact":null,"Literal":"# Title"},{"Kind":1,"Fact":0,"Literal":null}],"Layouts":{"0":{"Kind":0,"Lead":"","Continuation":""}}}""");
            Assert.Equal((SegmentKind.Literal, SegmentKind.FactText, BlockKind.Paragraph),
                (old.Segments[0].Kind, old.Segments[1].Kind, old.Layouts[0].Kind));
        }
    }
}
