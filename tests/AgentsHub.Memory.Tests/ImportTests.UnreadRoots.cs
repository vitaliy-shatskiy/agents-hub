using System.Diagnostics.CodeAnalysis;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

/// <summary>A configured root a run did not read is unread, never unconfigured: a new card it may show is classed the strictest and no card is lowered until a run reads every root.</summary>
public abstract partial class ImportTests
{
    private MemoryImportOptions OnlyPersonalOfBoth()
    {
        return new MemoryImportOptions([Roots().Roots[0]], false) { Configured = Roots().Roots };
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class UnreadRoots : ImportTests
    {
        [Trait("Category", "Integration")]
        [Fact]
        public async Task
            PartialImport_AConfiguredRootLeftOutShowsTheCardThroughAJunction_NewCardIsWork_Held_LoweredOnlyByACompleteRun()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "kettle.md");
            var link = Path.Combine(Work, "home");
            TestLinks.Junction(link, Personal);

            var r = await Importer().ImportAsync(OnlyPersonalOfBoth(), ChangeContext.Owner, None);
            Assert.Equal(_work, await CardOrgAsync(path));
            Assert.All(await FactsInFileOrderAsync(RealPaths.Resolve(path)), f => Assert.Equal(_work, f.OrgId));
            Assert.Contains(RealPaths.Resolve(path), r.OrgsHeld);

            r = await Importer().ImportAsync(OnlyPersonalOfBoth(), ChangeContext.Owner, None);
            Assert.Equal(_work, await CardOrgAsync(path));
            Assert.Contains(RealPaths.Resolve(path), r.OrgsHeld);

            Directory.Delete(link);
            Assert.Empty((await ImportAsync()).OrgsHeld);
            Assert.Equal(_personal, await CardOrgAsync(path));
            Assert.Empty((await Importer().ImportAsync(OnlyPersonalOfBoth(), ChangeContext.Owner, None)).OrgsHeld);
            Assert.Equal(_personal, await CardOrgAsync(path));
        }

        [Fact]
        public async Task PartialImport_TheRootLeftOutShowsTheFileThroughALink_NeverPersonal()
        {
            await StartAsync();
            if (!TryLink(Path.Combine(Work, "shared.md"), Path.Combine(Personal, "shared.md")))
                Assert.Skip("symbolic links cannot be created here");
            var real = RealPaths.Resolve(Path.Combine(Personal, "shared.md"));

            await Importer().ImportAsync(OnlyPersonalOfBoth(), ChangeContext.Owner, None);

            Assert.Equal(_work,
                await ReadAsync(db => db.Cards.Where(c => c.RealPath == real).Select(c => c.OrgId).SingleAsync()));
            Assert.Equal(_work, await ReadAsync(db => (from c in db.Cards
                                                       where c.RealPath == real
                                                       join cf in db.CardFacts on c.Id equals cf.CardId
                                                       where !cf.IsRemoved
                                                       join f in db.Facts on cf.FactId equals f.Id
                                                       select f.OrgId).SingleAsync()));
        }

        [Fact]
        public async Task NewCard_APersonalRootAbsent_IsTheStrictest_ItsIndexLineMayNameAWorkTerm()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "kettle.md");
            var options = Only([
                new MemoryRoot(Personal, "Personal", "AA"),
                new MemoryRoot(Path.Combine(_tree, "away", "memory"), "Personal", null)
            ]);

            var r = await Importer().ImportAsync(options, ChangeContext.Owner, None);

            Assert.Equal(_work, await CardOrgAsync(path));
            Assert.Contains(RealPaths.Resolve(path), r.OrgsHeld);
        }
    }
}