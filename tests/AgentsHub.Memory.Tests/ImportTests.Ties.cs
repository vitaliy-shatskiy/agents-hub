using System.Diagnostics.CodeAnalysis;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

/// <summary>Two work organisations of one class: a partial run or a service write never moves a card's row from one to the other.</summary>
public abstract partial class ImportTests
{
    private static bool AllOf((long Card, long[] Facts, long[] Positions, long[] Visibilities) o, long org)
    {
        return o.Card == org && o.Facts.Concat(o.Positions).Concat(o.Visibilities).All(x => x == org);
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class Ties : ImportTests
    {
        [Trait("Category", "Integration")]
        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, false, false)]
        [InlineData(true, true, false)]
        [InlineData(false, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, false, true)]
        [InlineData(true, true, true)]
        public async Task Tie_CardOfTwoWorkRoots_PartialRun_KeepsTheStoredOrg(bool globexFirst, bool partialReadsGlobex,
            bool edit)
        {
            await StartAsync();
            var globex = await _ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, None);
            var acme = Directory.CreateDirectory(Path.Combine(_tree, "acme", "memory")).FullName;
            var glob = Directory.CreateDirectory(Path.Combine(_tree, "glob", "memory")).FullName;
            File.WriteAllText(Path.Combine(acme, "x.md"), CardText("x", "X is a card of the first employer."));
            TestLinks.Junction(Path.Combine(glob, "shelf"), acme);
            var ra = new MemoryRoot(acme, "Acme", null);
            var rg = new MemoryRoot(glob, "Globex", null);
            IReadOnlyList<MemoryRoot> all = globexFirst ? [rg, ra] : [ra, rg];

            await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);
            var full = await OrgsOfAsync("x.md");
            if (edit)
                File.WriteAllText(Path.Combine(acme, "x.md"),
                    CardText("x", "X is a card of the first employer, edited."));
            await Importer()
                .ImportAsync(new MemoryImportOptions([partialReadsGlobex ? rg : ra], false) { Configured = all },
                    ChangeContext.Owner, None);
            var partial = await OrgsOfAsync("x.md");

            Assert.True(AllOf(full, full.Card), $"full {Orgs(full)}");
            Assert.True(AllOf(partial, full.Card),
                $"full {Orgs(full)}; partial {Orgs(partial)} (acme {_work}, globex {globex})");
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Tie_IndexLinesOfTwoWorkOrgs_RewrittenInAPartialRun_KeepTheirOwnOrg()
        {
            await StartAsync();
            var globex = await _ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, None);
            var acme = Directory.CreateDirectory(Path.Combine(_tree, "acme", "memory")).FullName;
            var glob = Directory.CreateDirectory(Path.Combine(_tree, "glob", "memory")).FullName;
            File.WriteAllText(Path.Combine(acme, "a.md"), CardText("a", "A is a card of the first employer."));
            File.WriteAllText(Path.Combine(glob, "b.md"), CardText("b", "B is a card of the second employer."));
            TestLinks.Junction(Path.Combine(Personal, "shelfa"), acme);
            TestLinks.Junction(Path.Combine(Personal, "shelfb"), glob);
            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"),
                "# Notes\n\n- [A](shelfa/a.md) - the first\n- [B](shelfb/b.md) - the second\n");
            var rp = new MemoryRoot(Personal, "Personal", "AA");
            IReadOnlyList<MemoryRoot> all = [rp, new(acme, "Acme", null), new(glob, "Globex", null)];

            await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);
            var before = (await LinesOfAsync(false)).Where(l => l.Raw.Contains("shelf", StringComparison.Ordinal))
                .Select(l => l.OrgId).ToList();
            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"),
                "# Notes, edited\n\n- [A](shelfa/a.md) - the first\n- [B](shelfb/b.md) - the second\n");
            await Importer().ImportAsync(new MemoryImportOptions([rp], false) { Configured = all }, ChangeContext.Owner,
                None);
            var after = (await LinesOfAsync(false)).Where(l => l.Raw.Contains("shelf", StringComparison.Ordinal))
                .Select(l => l.OrgId).ToList();

            Assert.Equal([_work, globex], before);
            Assert.Equal([_work, globex], after);
        }

        [Fact]
        public async Task Tie_IndexLineWhoseTermNowNamesTheOtherWorkOrg_PartialRunFollowsTheTerm()
        {
            await StartAsync();
            var globex = await _ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, None);
            var acme = Directory.CreateDirectory(Path.Combine(_tree, "acme", "memory")).FullName;
            File.WriteAllText(Path.Combine(acme, "a.md"), CardText("a", "A is a card of the first employer."));
            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"), "# Notes\n\n- the quarrymarker note\n");
            var rp = new MemoryRoot(Personal, "Personal", "AA");
            IReadOnlyList<MemoryRoot> all = [rp, new(acme, "Acme", null)];
            Terms = new WorkTermMatcher(new Dictionary<string, string> { ["quarrymarker"] = "Acme" });

            await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);
            var before = (await LinesOfAsync(false))
                .Where(l => l.Raw.Contains("quarrymarker", StringComparison.Ordinal)).Select(l => l.OrgId).ToList();
            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"), "# Notes, edited\n\n- the quarrymarker note\n");
            Terms = new WorkTermMatcher(new Dictionary<string, string> { ["quarrymarker"] = "Globex" });
            await Importer().ImportAsync(new MemoryImportOptions([rp], false) { Configured = all }, ChangeContext.Owner,
                None);
            var after = (await LinesOfAsync(false)).Where(l => l.Raw.Contains("quarrymarker", StringComparison.Ordinal))
                .Select(l => l.OrgId).ToList();

            Assert.Equal([_work], before);
            Assert.Equal([globex], after);
            Assert.NotEqual(_work, globex);
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Tie_ServiceFactOfTheOtherWorkOrg_TakesTheCardsOrg()
        {
            await StartAsync();
            var globex = await _ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, None);
            var acme = Directory.CreateDirectory(Path.Combine(_tree, "acme", "memory")).FullName;
            var glob = Directory.CreateDirectory(Path.Combine(_tree, "glob", "memory")).FullName;
            File.WriteAllText(Path.Combine(acme, "x.md"), CardText("x", "X is a card of the first employer."));
            TestLinks.Junction(Path.Combine(glob, "shelf"), acme);
            var ra = new MemoryRoot(acme, "Acme", null);
            var rg = new MemoryRoot(glob, "Globex", null);
            IReadOnlyList<MemoryRoot> all = [ra, rg];
            await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);
            var full = await OrgsOfAsync("x.md");
            await _db.Writer.WriteAsync(ChangeContext.Owner, async (s, c) =>
            {
                foreach (var d in await s.Db<MemoryDbContext>().Directories.ToListAsync(c))
                    d.State = DirectoryState.Flipped;
                await s.Db<MemoryDbContext>().SaveChangesAsync(c);
                return 0;
            }, None);

            var added = await _memory.AddFactAsync(
                new NewFact(globex, null, FactType.Reference, "Globex only quarrymarker fact.", Card: "x"),
                ChangeContext.Owner, None);
            var afterAdd = await OrgsOfAsync("x.md");
            File.WriteAllText(Path.Combine(acme, "x.md"),
                CardText("x", "X is a card of the first employer.\n\n- Globex only quarrymarker fact."));
            await Importer().ImportAsync(new MemoryImportOptions([rg], false) { Configured = all }, ChangeContext.Owner,
                None);
            var after = await OrgsOfAsync("x.md");

            Assert.Equal(_work, full.Card);
            Assert.Equal(_work, added.OrgId);
            Assert.True(AllOf(afterAdd, _work), $"after the add {Orgs(afterAdd)} (acme {_work}, globex {globex})");
            Assert.True(AllOf(after, _work), $"after the partial run {Orgs(after)} (acme {_work}, globex {globex})");
        }
    }
}