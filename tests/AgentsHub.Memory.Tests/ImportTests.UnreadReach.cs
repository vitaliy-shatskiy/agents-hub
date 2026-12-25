using System.Diagnostics.CodeAnalysis;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;

namespace AgentsHub.Memory.Tests;

/// <summary>A root a partial run leaves out is listed, not read: a new card no such root shows keeps its own root's organisation, one it shows is the strictest.</summary>
public abstract partial class ImportTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class UnreadReach : ImportTests
    {
        [Fact]
        public async Task PartialImport_TheRootLeftOutDoesNotShowTheNewCard_ItKeepsItsRootsOrganisation()
        {
            await StartAsync();
            var real = RealPaths.Resolve(Path.Combine(Personal, "kettle.md"));

            var r = await Importer().ImportAsync(OnlyPersonalOfBoth(), ChangeContext.Owner, None);

            Assert.Equal(_personal, await CardOrgAsync(real));
            Assert.All(await FactsInFileOrderAsync(real), f => Assert.Equal(_personal, f.OrgId));
            Assert.DoesNotContain(real, r.OrgsHeld);
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task PartialImport_TheRootLeftOutCannotBeListedInFull_EveryNewCardIsTheStrictest()
        {
            await StartAsync();
            // a junction in the left-out root whose target is away: what it shows is unknown
            var away = Directory.CreateDirectory(Path.Combine(_tree, "away")).FullName;
            TestLinks.Junction(Path.Combine(Work, "gone"), away);
            Directory.Delete(away);
            var real = RealPaths.Resolve(Path.Combine(Personal, "kettle.md"));

            var r = await Importer().ImportAsync(OnlyPersonalOfBoth(), ChangeContext.Owner, None);

            Assert.Equal(_work, await CardOrgAsync(real));
            Assert.Contains(real, r.OrgsHeld);
        }

        [Fact]
        public async Task PartialImport_AFileInTheRootLeftOutCannotBeResolved_EveryNewCardIsTheStrictest()
        {
            await StartAsync();
            // two links to each other: the listing shows them, no real path can be found, so what they show is unknown
            if (!TryLink(Path.Combine(Work, "loop-a.md"), Path.Combine(Work, "loop-b.md")) ||
                !TryLink(Path.Combine(Work, "loop-b.md"), Path.Combine(Work, "loop-a.md")))
                Assert.Skip("symbolic links cannot be created here");
            Assert.ThrowsAny<IOException>(() => RealPaths.Resolve(Path.Combine(Work, "loop-a.md")));
            var real = RealPaths.Resolve(Path.Combine(Personal, "kettle.md"));

            var r = await Importer().ImportAsync(OnlyPersonalOfBoth(), ChangeContext.Owner, None);

            Assert.Equal(_work, await CardOrgAsync(real));
            Assert.Contains(real, r.OrgsHeld);
        }

        [Fact]
        public async Task PartialImport_TheListingOfTheRootLeftOutRunsOutOfTime_EveryNewCardIsTheStrictest()
        {
            await StartAsync();
            var importer = new MemoryImporter(_db.Writer, _db.Reader, _ubt, _graph, Terms,
                    [new TaskIdParser(), new PathParser(), new CommitParser(), new CardLinkParser()])
            { ReachBudget = TimeSpan.Zero };
            var real = RealPaths.Resolve(Path.Combine(Personal, "kettle.md"));

            var r = await importer.ImportAsync(OnlyPersonalOfBoth(), ChangeContext.Owner, None);

            Assert.Equal(_work, await CardOrgAsync(real));
            Assert.Contains(real, r.OrgsHeld);
        }
    }
}