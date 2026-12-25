using System.Diagnostics.CodeAnalysis;
using AgentsHub.Memory.Persistence;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class SuccessorFacts : ImportTests
    {
        [Fact]
        public async Task NewCard_WorkRootAbsent_IsWork_Held_LoweredOnlyByACompleteRun()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "kettle.md");
            var away = Work + "-away";
            Directory.Move(Work, away);
            try
            {
                var r = await ImportAsync();
                Assert.Equal(_work, await CardOrgAsync(path));
                Assert.All(await FactsInFileOrderAsync(RealPaths.Resolve(path)), f => Assert.Equal(_work, f.OrgId));
                Assert.Contains(RealPaths.Resolve(path), r.OrgsHeld);

                r = await ImportAsync();
                Assert.Equal(_work, await CardOrgAsync(path));
                Assert.Contains(RealPaths.Resolve(path), r.OrgsHeld);
            }
            finally
            {
                Directory.Move(away, Work);
            }

            var complete = await ImportAsync();
            Assert.Empty(complete.OrgsHeld);
            Assert.Equal(_personal, await CardOrgAsync(path));
            Assert.All(await FactsInFileOrderAsync(RealPaths.Resolve(path)), f => Assert.Equal(_personal, f.OrgId));
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task NewCard_WorkRootsJunctionToTheSharedDirectoryFails_IsWork_Held()
        {
            await StartAsync();
            var shared = Directory.CreateDirectory(Path.Combine(_tree, "shared")).FullName;
            var path = Path.Combine(shared, "router.md");
            File.WriteAllText(path, CardText("router", "The router reboots at night."));
            TestLinks.Junction(Path.Combine(Personal, "shared"), shared);
            var gone = Directory.CreateDirectory(Path.Combine(_tree, "shared-old")).FullName;
            var link = Path.Combine(Work, "shared");
            TestLinks.Junction(link, gone);
            Directory.Delete(gone);

            var r = await ImportAsync();
            Assert.Contains(r.Unreadable, u => u.Path.EndsWith("shared", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(_work, await CardOrgAsync(path));
            Assert.Contains(RealPaths.Resolve(path), r.OrgsHeld);

            Directory.Delete(link);
            TestLinks.Junction(link, shared);
            r = await ImportAsync();
            Assert.Empty(r.OrgsHeld);
            Assert.Equal(_work, await CardOrgAsync(path));
        }

        [Fact]
        public async Task EditedFact_SuccessorKeepsEveryStaleReason_OnlyVerificationClearsThem()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "valve.md");
            var before = await CardAsync(path, Boiler, "The valve is behind the panel.", Filter);
            await CheckAsync(before[1].Id, "valve");
            await _memory.MarkStaleAsync([before[1].Id], "cited src/valve.cs changed", ChangeContext.Hub, None);
            await _memory.MarkStaleAsync([before[1].Id], "check file-exists: /checks/valve is gone", ChangeContext.Hub,
                None);
            var marked = await FactAsync(before[1].Id);

            var after = await CardAsync(path, Boiler, "The valve sits behind the panel.", Filter);
            var edited = after[1];
            Assert.Equal(before[1].Id, edited.SupersedesId);
            Assert.Equal((true, marked.StaleReason, marked.StaleAt),
                (edited.IsStale, edited.StaleReason, edited.StaleAt));

            await _memory.MarkCheckedAsync(edited.Id, DateTimeOffset.UtcNow, ChangeContext.Hub, None);
            Assert.Equal((true, "cited src/valve.cs changed"),
                ((await FactAsync(edited.Id)).IsStale, (await FactAsync(edited.Id)).StaleReason));
            await _memory.MarkVerifiedAsync(edited.Id, DateTimeOffset.UtcNow, ChangeContext.Owner, None);
            Assert.False((await FactAsync(edited.Id)).IsStale);
        }

        [Fact]
        public async Task EditedFact_JoinsAStandingFact_TheStaleReasonsCarryToIt()
        {
            await StartAsync();
            var standing = (await CardAsync(Path.Combine(Personal, "panel.md"), "The valve sits behind the panel."))[0];
            var path = Path.Combine(Personal, "valve.md");
            var before = await CardAsync(path, Filter, "The valve is behind the panel.");
            await _memory.MarkStaleAsync([before[1].Id], "cited src/valve.cs changed", ChangeContext.Hub, None);

            var after = await CardAsync(path, Filter, "The valve sits behind the panel.");

            Assert.Equal((standing.Id, (long?)null), (after[1].Id, after[1].SupersedesId));
            Assert.NotNull((await FactAsync(before[1].Id)).ValidTo);
            Assert.Equal((true, "cited src/valve.cs changed"), (after[1].IsStale, after[1].StaleReason));
        }

        [Fact]
        public async Task EditedFact_JoinsAStandingFact_OldFactStillHeldElsewhere_NothingCarries()
        {
            await StartAsync();
            var standing = (await CardAsync(Path.Combine(Personal, "panel.md"), "The valve sits behind the panel."))[0];
            var path = Path.Combine(Personal, "valve.md");
            var before = await CardAsync(path, Filter, "The valve is behind the panel.");
            var other = await CardAsync(Path.Combine(Personal, "valve-copy.md"), "The valve is behind the panel.");
            Assert.Equal(before[1].Id, other[0].Id);
            await _memory.MarkStaleAsync([before[1].Id], "cited src/valve.cs changed", ChangeContext.Hub, None);

            var after = await CardAsync(path, Filter, "The valve sits behind the panel.");

            Assert.Equal(standing.Id, after[1].Id);
            Assert.False(after[1].IsStale);
            var old = await FactAsync(before[1].Id);
            Assert.Equal(((DateTimeOffset?)null, true), (old.ValidTo, old.IsStale));
        }

        [Fact]
        public async Task EditedFact_StricterFactJoinsALessStrictOne_OnlyTheMarkCarries()
        {
            await StartAsync(Contoso);
            var standing = (await CardAsync(Path.Combine(Personal, "panel.md"), "The valve sits behind the panel."))[0];
            var path = Path.Combine(Personal, "valve.md");
            var before = await CardAsync(path, "# Contoso kitchen", "The valve is behind the panel.");
            Assert.Equal(_work, Assert.Single(before).OrgId);
            await _memory.MarkStaleAsync([before[0].Id], "cited src/contoso-valve.cs changed", ChangeContext.Hub,
                None);

            var after = Assert.Single(await CardAsync(path, "# Kitchen", "The valve sits behind the panel."));

            Assert.Equal((standing.Id, _personal), (after.Id, after.OrgId));
            Assert.NotNull((await FactAsync(before[0].Id)).ValidTo);
            Assert.Equal((true, "carried from a stricter card"), (after.IsStale, after.StaleReason));
        }

        [Fact]
        public async Task EditedFact_JoinsAFactVerifiedAfterTheOldWentStale_OlderReasonsDoNotCarry()
        {
            await StartAsync();
            var standing = (await CardAsync(Path.Combine(Personal, "panel.md"), "The valve sits behind the panel."))[0];
            var path = Path.Combine(Personal, "valve.md");
            var before = await CardAsync(path, Filter, "The valve is behind the panel.");
            await _memory.MarkStaleAsync([before[1].Id], "cited src/valve.cs changed", ChangeContext.Hub, None);
            _db.Time.Advance(TimeSpan.FromMinutes(1));
            await _memory.MarkVerifiedAsync(standing.Id, _db.Time.GetUtcNow(), ChangeContext.Owner, None);

            var after = await CardAsync(path, Filter, "The valve sits behind the panel.");

            Assert.Equal(standing.Id, after[1].Id);
            Assert.NotNull((await FactAsync(before[1].Id)).ValidTo);
            Assert.False(after[1].IsStale);
        }

        [Fact]
        public async Task EditedFact_JoinsAVerifiedFact_OldFactGainedAReasonAfter_TheReasonsCarry()
        {
            await StartAsync();
            var standing = (await CardAsync(Path.Combine(Personal, "panel.md"), "The valve sits behind the panel."))[0];
            var path = Path.Combine(Personal, "valve.md");
            var before = await CardAsync(path, Filter, "The valve is behind the panel.");
            await _memory.MarkStaleAsync([before[1].Id], "cited src/valve.cs changed", ChangeContext.Hub, None);
            _db.Time.Advance(TimeSpan.FromMinutes(1));
            await _memory.MarkVerifiedAsync(standing.Id, _db.Time.GetUtcNow(), ChangeContext.Owner, None);
            _db.Time.Advance(TimeSpan.FromMinutes(1));
            await _memory.MarkStaleAsync([before[1].Id], "cited src/valve-map.cs changed", ChangeContext.Hub, None);

            var after = await CardAsync(path, Filter, "The valve sits behind the panel.");

            Assert.Equal(standing.Id, after[1].Id);
            Assert.Equal((true, "cited src/valve.cs changed\ncited src/valve-map.cs changed"),
                (after[1].IsStale, after[1].StaleReason));
        }

        [Fact]
        public async Task EditedFact_SuccessorKeepsTheRuleTrigger()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "search.md");
            var before = await CardAsync(path, Boiler, "Search through the graph, not grep.", Filter);
            await _db.Writer.WriteAsync(ChangeContext.Owner, async (s, ct) =>
            {
                var db = s.Db<MemoryDbContext>();
                var f = await db.Facts.SingleAsync(x => x.Id == before[1].Id, ct);
                (f.TriggerTool, f.TriggerMatch) = ("Bash|PowerShell", @"\bgrep\b");
                await db.SaveChangesAsync(ct);
                return 0;
            }, None);

            var after = await CardAsync(path, Boiler, "Search through the graph, never grep.", Filter);

            Assert.Equal(before[1].Id, after[1].SupersedesId);
            Assert.Equal(("Bash|PowerShell", @"\bgrep\b"), (after[1].TriggerTool, after[1].TriggerMatch));
        }

        [Fact]
        public async Task SharedWorkFact_OneHolderTurnsPersonal_CarriesTheFlagWithANeutralReason_NoCheckArgs()
        {
            await StartAsync(Contoso);
            var p1 = Path.Combine(Personal, "tea-a.md");
            var p2 = Path.Combine(Personal, "tea-b.md");
            File.WriteAllText(p1, CardText("tea-a", "# Contoso kitchen\n\nThe tea is green."));
            File.WriteAllText(p2, CardText("tea-b", "# Contoso kitchen\n\nThe tea is green."));
            await ImportAsync();
            var shared = Assert.Single(await FactsInFileOrderAsync(RealPaths.Resolve(p1)));
            Assert.Equal((shared.Id, _work),
                (Assert.Single(await FactsInFileOrderAsync(RealPaths.Resolve(p2))).Id, shared.OrgId));
            await CheckAsync(shared.Id, "tea");
            await _memory.MarkStaleAsync([shared.Id], "check file-exists: /checks/contoso-tea is gone",
                ChangeContext.Hub, None);

            File.WriteAllText(p2, CardText("tea-b", "# Kitchen\n\nThe tea is green."));
            await ImportAsync();
            var personal = Assert.Single(await FactsInFileOrderAsync(RealPaths.Resolve(p2)));
            Assert.NotEqual(shared.Id, personal.Id);
            Assert.Equal(_personal, personal.OrgId);
            Assert.Equal((true, "carried from a stricter card", (string?)null, (string?)null),
                (personal.IsStale, personal.StaleReason, personal.CheckId, personal.CheckArgs));
            var work = await FactAsync(shared.Id);
            Assert.Equal((_work, "file-exists"), (work.OrgId, work.CheckId));
        }
    }
}