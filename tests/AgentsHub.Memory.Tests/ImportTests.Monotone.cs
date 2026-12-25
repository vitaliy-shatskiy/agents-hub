using System.Diagnostics.CodeAnalysis;
using AgentsHub.Memory.Import;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

/// <summary>A run that did not read every root never lowers a row the import wrote from a memory file, and every row is at least as strict as the file it comes from.</summary>
public abstract partial class ImportTests
{
    private const string PayrollIndex = "# Payroll runbook of the client\n\n- [Delta](delta.md) - the folder card\n";

    private (IReadOnlyList<MemoryRoot> All, MemoryImportOptions Partial, string Org) ShelfOfAWorkDirectory(
        string index = PayrollIndex)
    {
        var org = Directory.CreateDirectory(Path.Combine(_tree, "org", "memory")).FullName;
        Directory.CreateDirectory(Path.Combine(org, "sub"));
        File.WriteAllText(Path.Combine(org, "sub", "delta.md"), CardText("delta", "Delta is a card."));
        File.WriteAllText(Path.Combine(org, "sub", "INDEX.md"), index);
        TestLinks.Junction(Path.Combine(Personal, "shelf"), org);
        IReadOnlyList<MemoryRoot> all = [new(Personal, "Personal", "AA"), new(org, "Acme", null)];
        return (all, new MemoryImportOptions([all[0]], false) { Configured = all }, org);
    }

    private Task<List<(string Raw, long OrgId)>> LinesOfAsync(bool nested)
    {
        return ReadAsync(async db =>
            (await db.IndexLines.Where(l => !l.IsRemoved && (nested ? l.IndexName != "" : l.IndexName == ""))
                .OrderBy(l => l.DirectoryId).ThenBy(l => l.Ordinal)
                .Select(l => new { l.Raw, l.OrgId }).ToListAsync()).Select(l => (l.Raw, l.OrgId)).ToList());
    }

    private Task<List<long>> NestedRowOrgsAsync()
    {
        return ReadAsync(db =>
            db.NestedIndexes.Where(n => !n.IsRemoved).OrderBy(n => n.Id).Select(n => n.OrgId).ToListAsync());
    }

    private async Task<(long Card, long[] Facts, long[] Positions, long[] Visibilities)> OrgsOfAsync(string file)
    {
        return await ReadAsync(async db =>
        {
            var card = await db.Cards.SingleAsync(c => c.RealPath.EndsWith(file));
            var facts = await (from x in db.CardFacts
                               where x.CardId == card.Id && !x.IsRemoved
                               join f in db.Facts on x.FactId equals f.Id
                               select f.OrgId).ToArrayAsync();
            var positions = await db.CardFacts.Where(x => x.CardId == card.Id && !x.IsRemoved).Select(x => x.OrgId)
                .ToArrayAsync();
            var shown = await db.CardVisibilities.Where(v => v.CardId == card.Id && !v.IsRemoved).Select(v => v.OrgId)
                .ToArrayAsync();
            return (card.OrgId, facts, positions, shown);
        });
    }

    private static string Orgs((long Card, long[] Facts, long[] Positions, long[] Visibilities) o)
    {
        return
            $"card {o.Card} facts [{string.Join(",", o.Facts)}] positions [{string.Join(",", o.Positions)}] visibilities [{string.Join(",", o.Visibilities)}]";
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class Monotone : ImportTests
    {
        [Trait("Category", "Integration")]
        [Fact]
        public async Task Monotone_NestedIndexLinesAndRow_TwoPartialRuns_NeverLowered()
        {
            await StartAsync();
            var (all, partial, _) = ShelfOfAWorkDirectory();

            await Importer().ImportAsync(partial, ChangeContext.Owner, None);
            var lines1 = await LinesOfAsync(true);
            var rows1 = await NestedRowOrgsAsync();
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);

            Assert.Equal(3, lines1.Count);
            Assert.All(lines1, l => Assert.Equal(_work, l.OrgId));
            Assert.Equal([_work], rows1);
            Assert.Equal(lines1, await LinesOfAsync(true));
            Assert.Equal(rows1, await NestedRowOrgsAsync());
            await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);
            Assert.All(await LinesOfAsync(true), l => Assert.Equal(_work, l.OrgId));
            Assert.All(await NestedRowOrgsAsync(), o => Assert.Equal(_work, o));
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Monotone_NestedIndexRewrittenBetweenTwoPartialRuns_NewLinesNeverBelowTheLinesTheyReplace()
        {
            await StartAsync();
            var (_, partial, org) = ShelfOfAWorkDirectory();
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);

            File.WriteAllText(Path.Combine(org, "sub", "INDEX.md"),
                PayrollIndex + "- [Echo](echo.md) - a card not written yet\n");
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);

            var lines = await LinesOfAsync(true);
            Assert.Equal(4, lines.Count);
            Assert.All(lines, l => Assert.Equal(_work, l.OrgId));
            Assert.Equal([_work], await NestedRowOrgsAsync());
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Monotone_MemoryIndexOfAnAliasRoot_TwoPartialRuns_NeverLowered()
        {
            await StartAsync();
            File.WriteAllText(Path.Combine(Work, "MEMORY.md"),
                "# Notes on the client payroll\n\n- [VPN](vpn.md) - the tunnel\n");
            var alias = Path.Combine(_tree, "alias");
            TestLinks.Junction(alias, Work);
            IReadOnlyList<MemoryRoot> all = [new(alias, "Personal", null), new(Work, "Acme", "WW")];
            var partial = new MemoryImportOptions([all[0]], false) { Configured = all };

            await Importer().ImportAsync(partial, ChangeContext.Owner, None);
            var lines1 = await LinesOfAsync(false);
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);

            Assert.Equal(3, lines1.Count);
            Assert.All(lines1, l => Assert.Equal(_work, l.OrgId));
            Assert.Equal(lines1, await LinesOfAsync(false));

            // rewritten in a partial run: the new lines are never below the lines they replace
            File.WriteAllText(Path.Combine(Work, "MEMORY.md"),
                "# Notes on the client payroll, edited\n\n- [VPN](vpn.md) - the tunnel\n");
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);
            var lines3 = await LinesOfAsync(false);
            Assert.Equal(3, lines3.Count);
            Assert.All(lines3, l => Assert.Equal(_work, l.OrgId));
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Monotone_CardAndEveryRowItWrites_TwoPartialRuns_NeverLowered()
        {
            await StartAsync();
            var (_, partial, _) = ShelfOfAWorkDirectory();

            async Task<List<long>> RowsAsync()
            {
                return await ReadAsync(async db =>
                {
                    var card = await db.Cards.SingleAsync(c => c.RealPath.EndsWith("delta.md"));
                    var orgs = new List<long> { card.OrgId };
                    orgs.AddRange(await db.CardFacts.Where(x => x.CardId == card.Id && !x.IsRemoved)
                        .OrderBy(x => x.Ordinal).Select(x => x.OrgId).ToListAsync());
                    orgs.AddRange(await (from x in db.CardFacts
                                         where x.CardId == card.Id && !x.IsRemoved
                                         join f in db.Facts on x.FactId equals f.Id
                                         orderby x.Ordinal
                                         select f.OrgId).ToListAsync());
                    orgs.AddRange(await db.CardVisibilities.Where(v => v.CardId == card.Id && !v.IsRemoved)
                        .Select(v => v.OrgId).ToListAsync());
                    return orgs;
                });
            }

            await Importer().ImportAsync(partial, ChangeContext.Owner, None);
            var rows1 = await RowsAsync();
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);

            Assert.True(rows1.Count >= 4, string.Join(",", rows1));
            Assert.All(rows1, o => Assert.Equal(_work, o));
            Assert.Equal(rows1, await RowsAsync());
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task IndexFloor_ADirectoryNotReadThatHoldsTheIndex_FloorsTheRowsShownByAnother()
        {
            await StartAsync();
            var (all, partial, _) = ShelfOfAWorkDirectory(PayrollIndex.Replace("Payroll runbook of the client", "Notes",
                StringComparison.Ordinal));
            await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);
            var lines1 = await LinesOfAsync(true);
            Assert.All(lines1, l => Assert.Equal(_work, l.OrgId));

            await Importer().ImportAsync(partial, ChangeContext.Owner, None);
            Assert.Equal(lines1, await LinesOfAsync(true));
            await Importer().ImportAsync(Only([all[0]]), ChangeContext.Owner, None);
            Assert.Equal(lines1, await LinesOfAsync(true));
            Assert.All(await NestedRowOrgsAsync(), o => Assert.Equal(_work, o));
        }

        [Fact]
        public async Task IndexFloor_ANewIndexInAPartialRun_IsTheStrictest()
        {
            await StartAsync();
            Directory.CreateDirectory(Path.Combine(Personal, "kit"));
            File.WriteAllText(Path.Combine(Personal, "kit", "INDEX.md"), "# Kit\n");

            await Importer().ImportAsync(OnlyPersonalOfBoth(), ChangeContext.Owner, None);

            Assert.Equal(_work, (await LinesOfAsync(true)).Single().OrgId);
            Assert.Equal([_work], await NestedRowOrgsAsync());
            await ImportAsync();
            Assert.Equal(_personal, (await LinesOfAsync(true)).Single().OrgId);
            Assert.Equal([_personal], await NestedRowOrgsAsync());
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task MemoryIndex_ADotSlashEntry_ListsTheCard_ItsLineIsOfTheCard()
        {
            await StartAsync();
            var org = Directory.CreateDirectory(Path.Combine(_tree, "org", "memory")).FullName;
            File.WriteAllText(Path.Combine(org, "x.md"), CardText("x", "X is a card."));
            TestLinks.Junction(Path.Combine(Personal, "shelf"), org);
            File.AppendAllText(Path.Combine(Personal, "MEMORY.md"), "- [X again](./shelf/x.md) - dot slash\n");
            IReadOnlyList<MemoryRoot> all = [new(Personal, "Personal", "AA"), new(org, "Acme", null)];

            var r = await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);

            var line = await ReadAsync(db => (from l in db.IndexLines
                                              where !l.IsRemoved && l.Raw.Contains("./shelf/x.md")
                                              join d in db.Directories on l.DirectoryId equals d.Id
                                              where d.Path == Personal
                                              select l.OrgId).SingleAsync());
            Assert.Equal(_work, line);
            Assert.DoesNotContain(r.Unindexed, u => u.File.EndsWith("x.md", StringComparison.Ordinal));
        }

        [Fact]
        public async Task NestedIndex_OnlyINDEXmdExactly_ACardNamedIndexInLowerCaseIsACard()
        {
            await StartAsync();
            Directory.CreateDirectory(Path.Combine(Personal, "kit"));
            File.WriteAllText(Path.Combine(Personal, "kit", "index.md"),
                CardText("index", "The kit index is a card here."));

            await ImportAsync();

            Assert.Single(await ReadAsync(db => db.Cards.Where(c => c.RealPath.EndsWith("index.md")).ToListAsync()));
            Assert.Empty(await NestedRowOrgsAsync());
        }

        [Fact]
        public async Task Unindexed_APartialRun_SaysItWasNotComputed_VerifyAsTheImport()
        {
            await StartAsync();

            Assert.True((await Importer().ImportAsync(OnlyPersonalOfBoth(), ChangeContext.Owner, None))
                .UnindexedNotComputed);
            Assert.True((await Importer().VerifyAsync(OnlyPersonalOfBoth(), None)).UnindexedNotComputed);
            var full = await ImportAsync();
            Assert.False(full.UnindexedNotComputed);
            var verify = await Importer().VerifyAsync(Roots(), None);
            Assert.False(verify.UnindexedNotComputed);
            Assert.NotEmpty(verify.Unindexed);
            Assert.Equal(full.Unindexed, verify.Unindexed);
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Monotone_ATieOfTwoWorkRoots_PartialRun_NeverMovesTheCardToTheOtherWorkOrg()
        {
            await StartAsync();
            await _ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, None);
            var acme = Directory.CreateDirectory(Path.Combine(_tree, "acme", "memory")).FullName;
            var glob = Directory.CreateDirectory(Path.Combine(_tree, "glob", "memory")).FullName;
            File.WriteAllText(Path.Combine(acme, "x.md"), CardText("x", "X is a card of the first employer."));
            TestLinks.Junction(Path.Combine(glob, "shelf"), acme);
            IReadOnlyList<MemoryRoot> all = [new(acme, "Acme", null), new(glob, "Globex", null)];

            await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);
            var full = await OrgsOfAsync("x.md");
            await Importer().ImportAsync(new MemoryImportOptions([all[1]], false) { Configured = all },
                ChangeContext.Owner, None);
            var partial = await OrgsOfAsync("x.md");

            Assert.Equal(_work, full.Card);
            Assert.True(
                partial.Card == _work && partial.Facts.Concat(partial.Positions).Concat(partial.Visibilities)
                    .All(o => o == _work), Orgs(partial));
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Monotone_ATermOfAnotherWorkOrg_PartialRun_NeverMovesTheCard()
        {
            await StartAsync(new Dictionary<string, string> { ["Initech"] = "Globex" });
            var globex = await _ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, None);
            var acme = Directory.CreateDirectory(Path.Combine(_tree, "acme", "memory")).FullName;
            File.WriteAllText(Path.Combine(acme, "y.md"),
                CardText("y", "Y quarrymarker is a card that mentions Initech."));
            TestLinks.Junction(Path.Combine(Personal, "shelf"), acme);
            IReadOnlyList<MemoryRoot> all = [new(Personal, "Personal", "AA"), new(acme, "Acme", null)];

            await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);
            var full = await OrgsOfAsync("y.md");
            await Importer().ImportAsync(new MemoryImportOptions([all[0]], false) { Configured = all },
                ChangeContext.Owner, None);
            var partial = await OrgsOfAsync("y.md");

            Assert.Equal(_work, full.Card);
            Assert.True(
                partial.Card == _work && partial.Facts.Concat(partial.Positions).Concat(partial.Visibilities)
                    .All(o => o == _work), Orgs(partial));
            Assert.Empty(await _memory.SearchFactsAsync("quarrymarker", OrgScope.Organisation(globex), 5, None));
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Monotone_MemoryIndexRewrittenThroughAnAliasOfAnotherWorkOrg_KeepsTheOrgItsLinesHeld()
        {
            await StartAsync();
            await _ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, None);
            File.WriteAllText(Path.Combine(Work, "MEMORY.md"), "# Notes\n\n- [VPN](vpn.md) - the tunnel\n");
            var alias = Path.Combine(_tree, "alias");
            TestLinks.Junction(alias, Work);
            IReadOnlyList<MemoryRoot> all = [new(Work, "Acme", "WW"), new(alias, "Globex", null)];
            await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);
            Assert.All(await LinesOfAsync(false), l => Assert.Equal(_work, l.OrgId));

            File.WriteAllText(Path.Combine(Work, "MEMORY.md"), "# Notes, edited\n\n- [VPN](vpn.md) - the tunnel\n");
            await Importer().ImportAsync(new MemoryImportOptions([all[1]], false) { Configured = all },
                ChangeContext.Owner, None);

            var lines = await ReadAsync(db => (from l in db.IndexLines
                                               where !l.IsRemoved && l.IndexName == ""
                                               join d in db.Directories on l.DirectoryId equals d.Id
                                               where d.Path == alias
                                               select l.OrgId).ToListAsync());
            Assert.Equal(3, lines.Count);
            Assert.All(lines, o => Assert.Equal(_work, o));
        }

        [Fact]
        public async Task Monotone_ABackFlowThatReadEveryRoot_NeverLowersIndexLinesOrTheNestedRow()
        {
            await StartAsync();
            Directory.CreateDirectory(Path.Combine(Personal, "kit"));
            File.WriteAllText(Path.Combine(Personal, "kit", "INDEX.md"), "# Kit\n");

            IReadOnlyList<MemoryRoot> AsOrg(string org)
            {
                return [new MemoryRoot(Personal, org, null), Roots().Roots[1]];
            }

            await Importer().ImportAsync(Only(AsOrg("Acme")), ChangeContext.Owner, None);
            var lines1 = await ReadAsync(db => (from l in db.IndexLines
                                                where !l.IsRemoved
                                                join d in db.Directories on l.DirectoryId equals d.Id
                                                where d.Path == Personal
                                                select l.OrgId).ToListAsync());
            Assert.True(lines1.Count > 1);
            Assert.All(lines1, o => Assert.Equal(_work, o));

            Task<List<long>> CardOrgsAsync()
            {
                return ReadAsync(db => (from v in db.CardVisibilities
                                        where !v.IsRemoved
                                        join d in db.Directories on v.DirectoryId equals d.Id
                                        where d.Path == Personal
                                        join c in db.Cards on v.CardId equals c.Id
                                        select c.OrgId).ToListAsync());
            }

            Assert.NotEmpty(await CardOrgsAsync());
            Assert.All(await CardOrgsAsync(), o => Assert.Equal(_work, o));

            await Importer().ImportAsync(Only(AsOrg("Personal")) with { HoldOrganisations = true }, ChangeContext.Owner,
                None);
            Assert.Equal(lines1, await ReadAsync(db => (from l in db.IndexLines
                                                        where !l.IsRemoved
                                                        join d in db.Directories on l.DirectoryId equals d.Id
                                                        where d.Path == Personal
                                                        select l.OrgId).ToListAsync()));
            Assert.Equal([_work], await NestedRowOrgsAsync());
            Assert.All(await CardOrgsAsync(), o => Assert.Equal(_work, o));

            await Importer().ImportAsync(Only(AsOrg("Personal")), ChangeContext.Owner, None);
            Assert.Equal([_personal], await NestedRowOrgsAsync());
            Assert.All(await CardOrgsAsync(), o => Assert.Equal(_personal, o));
        }
    }
}