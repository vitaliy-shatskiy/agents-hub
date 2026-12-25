using System.Diagnostics.CodeAnalysis;
using AgentsHub.Memory.Import;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

/// <summary>An index file is classed as a card is: every row derived from it is of the strictest root that shows its bytes, never of the directory alone.</summary>
public abstract partial class ImportTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class NestedIndex : ImportTests
    {
        [Trait("Category", "Integration")]
        [Fact]
        public async Task NestedIndex_SeenThroughAJunction_EveryRowIsOfTheStrictestRootThatShowsIt()
        {
            await StartAsync();
            var org = Directory.CreateDirectory(Path.Combine(_tree, "org", "memory")).FullName;
            Directory.CreateDirectory(Path.Combine(org, "sub"));
            File.WriteAllText(Path.Combine(org, "sub", "delta.md"), CardText("delta", "Delta is a card."));
            File.WriteAllText(Path.Combine(org, "sub", "INDEX.md"),
                "# A heading with no entries\n\n- [Delta](delta.md) - the folder card\n");
            TestLinks.Junction(Path.Combine(Personal, "shelf"), org);
            IReadOnlyList<MemoryRoot> roots = [new(Personal, "Personal", "AA"), new(org, "Acme", null)];

            await Importer().ImportAsync(Only(roots), ChangeContext.Owner, None);

            var lines = await ReadAsync(db =>
                db.IndexLines.Where(l => !l.IsRemoved && l.IndexName != "").ToListAsync());
            Assert.Equal(6, lines.Count);
            Assert.All(lines, l => Assert.Equal(_work, l.OrgId));
            var rows = await ReadAsync(db => db.NestedIndexes.ToListAsync());
            Assert.Equal(2, rows.Count);
            Assert.All(rows, n => Assert.Equal(_work, n.OrgId));
        }

        [Fact]
        public async Task NestedIndex_AWorkTermInTheNameItIsShownUnder_MakesItsRowsWork()
        {
            await StartAsync(new Dictionary<string, string> { ["Contoso"] = "Acme" });
            Directory.CreateDirectory(Path.Combine(Personal, "Contoso"));
            File.WriteAllText(Path.Combine(Personal, "Contoso", "INDEX.md"), "# Notes\n");

            await ImportAsync();

            Assert.Equal(_work,
                (await ReadAsync(db => db.IndexLines.SingleAsync(l => !l.IsRemoved && l.IndexName != ""))).OrgId);
            Assert.Equal(_work, (await ReadAsync(db => db.NestedIndexes.SingleAsync())).OrgId);
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task MemoryIndex_OfADirectoryTwoRootsShow_IsOfTheStrictest()
        {
            await StartAsync();
            File.WriteAllText(Path.Combine(Work, "MEMORY.md"), "# Work\n\n- [VPN](vpn.md) - the tunnel\n");
            var alias = Path.Combine(_tree, "alias");
            TestLinks.Junction(alias, Work);
            IReadOnlyList<MemoryRoot> roots = [new(alias, "Personal", null), new(Work, "Acme", "WW")];

            await Importer().ImportAsync(Only(roots), ChangeContext.Owner, None);

            var lines = await ReadAsync(db => db.IndexLines.Where(l => !l.IsRemoved).ToListAsync());
            Assert.Equal(6, lines.Count);
            Assert.All(lines, l => Assert.Equal(_work, l.OrgId));
        }

        [Fact]
        public async Task Unindexed_APartialRun_ListsNone_AnIndexItDidNotReadMayListTheCard()
        {
            await StartAsync();

            var r = await Importer().ImportAsync(OnlyPersonalOfBoth(), ChangeContext.Owner, None);

            Assert.Empty(r.Unindexed);
            Assert.NotEmpty((await ImportAsync()).Unindexed);
        }
    }
}