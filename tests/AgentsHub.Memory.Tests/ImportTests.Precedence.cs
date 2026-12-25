using System.Diagnostics.CodeAnalysis;
using AgentsHub.Memory.Import;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Memory.Tests;

/// <summary>An index line's organisation in a partial run: the strictest class among its candidates; on a tie of two work organisations the card it lists, then a work term, then its own old line, the strictest old line, the file's floor.</summary>
public abstract partial class ImportTests
{
    private const string TwoShelves = "- [A](shelfa/a.md) - the first\n- [B](shelfb/b.md) - the second\n";

    private async Task<(long Globex, MemoryImportOptions Partial)> TwoWorkShelvesAsync(string memory,
        string? nested = null)
    {
        var globex = await _ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, None);
        var acme = Directory.CreateDirectory(Path.Combine(_tree, "acme", "memory")).FullName;
        var glob = Directory.CreateDirectory(Path.Combine(_tree, "glob", "memory")).FullName;
        File.WriteAllText(Path.Combine(acme, "a.md"), CardText("a", "A is a card of the first employer."));
        File.WriteAllText(Path.Combine(glob, "b.md"), CardText("b", "B is a card of the second employer."));
        TestLinks.Junction(Path.Combine(Personal, "shelfa"), acme);
        TestLinks.Junction(Path.Combine(Personal, "shelfb"), glob);
        File.WriteAllText(Path.Combine(Personal, "MEMORY.md"), memory);
        if (nested is not null)
        {
            Directory.CreateDirectory(Path.Combine(Personal, "kit"));
            File.WriteAllText(Path.Combine(Personal, "kit", "INDEX.md"), nested);
        }

        IReadOnlyList<MemoryRoot> all =
            [new(Personal, "Personal", "AA"), new(acme, "Acme", null), new(glob, "Globex", null)];
        await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);
        return (globex, new MemoryImportOptions([all[0]], false) { Configured = all });
    }

    private async Task<List<long>> ShelfLineOrgsAsync(bool nested = false)
    {
        return (await LinesOfAsync(nested)).Where(l => l.Raw.Contains("shelf", StringComparison.Ordinal))
            .Select(l => l.OrgId).ToList();
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class Precedence : ImportTests
    {
        [Trait("Category", "Integration")]
        [Fact]
        public async Task Precedence_EditedLineOfTheSecondWorkOrg_PartialRun_FollowsItsCard()
        {
            await StartAsync();
            var (globex, partial) = await TwoWorkShelvesAsync("# Notes\n\n" + TwoShelves);
            Assert.Equal([_work, globex], await ShelfLineOrgsAsync());

            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"),
                "# Notes\n\n- [A](shelfa/a.md) - the first\n- [B](shelfb/b.md) - the second, edited\n");
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);

            Assert.Equal([_work, globex], await ShelfLineOrgsAsync());
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Precedence_EditedLineOfANestedIndex_PartialRun_FollowsItsCard()
        {
            await StartAsync();
            var (globex, partial) = await TwoWorkShelvesAsync("# Notes\n\n" + TwoShelves,
                "# Kit\n\n- [A](../shelfa/a.md) - the first\n- [B](../shelfb/b.md) - the second\n");
            Assert.Equal([_work, globex], await ShelfLineOrgsAsync(true));

            File.WriteAllText(Path.Combine(Personal, "kit", "INDEX.md"),
                "# Kit\n\n- [A](../shelfa/a.md) - the first\n- [B](../shelfb/b.md) - the second, edited\n");
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);

            Assert.Equal([_work, globex], await ShelfLineOrgsAsync(true));
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Precedence_ReorderedLines_PartialRun_KeepTheirOwnOrg()
        {
            await StartAsync();
            var (globex, partial) = await TwoWorkShelvesAsync("# Notes\n\n" + TwoShelves);

            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"),
                "# Notes\n\n- [B](shelfb/b.md) - the second\n- [A](shelfa/a.md) - the first\n");
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);

            Assert.Equal([globex, _work], await ShelfLineOrgsAsync());
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Precedence_DuplicatedLineWithBomAndCrlf_PartialRun_EachCopyFollowsItsCard()
        {
            await StartAsync();
            var (globex, partial) = await TwoWorkShelvesAsync("# Notes\n\n" + TwoShelves);

            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"),
                "﻿# Notes, edited\r\n\r\n- [A](shelfa/a.md) - the first\r\n- [B](shelfb/b.md) - the second\r\n- [B](shelfb/b.md) - the second\r\n");
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);

            Assert.Equal([_work, globex, globex], await ShelfLineOrgsAsync());
        }

        [Fact]
        public async Task Precedence_UnchangedLineOfAPersonalCardThatGainedAWorkTerm_PartialRun_RisesToWork()
        {
            await StartAsync();
            Terms = new WorkTermMatcher(new Dictionary<string, string> { ["quarrymarker"] = "Acme" });
            File.WriteAllText(Path.Combine(Personal, "p.md"), CardText("p", "P is a personal card."));
            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"), "# Notes\n\n- [P](p.md) - a note\n");
            var rp = new MemoryRoot(Personal, "Personal", "AA");
            IReadOnlyList<MemoryRoot> all = [rp];
            await Importer().ImportAsync(Only(all), ChangeContext.Owner, None);
            var before = (await LinesOfAsync(false)).Single(l => l.Raw.Contains("p.md", StringComparison.Ordinal))
                .OrgId;

            File.WriteAllText(Path.Combine(Personal, "p.md"),
                CardText("p", "P is a personal card about quarrymarker."));
            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"), "# Notes, edited\n\n- [P](p.md) - a note\n");
            await Importer().ImportAsync(new MemoryImportOptions([rp], false) { Configured = all }, ChangeContext.Owner,
                None);

            Assert.Equal(_personal, before);
            Assert.Equal(_work,
                (await LinesOfAsync(false)).Single(l => l.Raw.Contains("p.md", StringComparison.Ordinal)).OrgId);
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Precedence_NewPlainLine_PartialRun_TakesTheStrictestOldLine()
        {
            await StartAsync();
            var (globex, partial) =
                await TwoWorkShelvesAsync(
                    "# Notes\n\n- [B](shelfb/b.md) - the second\n- [A](shelfa/a.md) - the first\n");

            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"),
                "# Notes\n\n- [B](shelfb/b.md) - the second\n- [A](shelfa/a.md) - the first\n- a plain note\n");
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);

            Assert.Equal(globex,
                (await LinesOfAsync(false)).Single(l => l.Raw.Contains("plain note", StringComparison.Ordinal)).OrgId);
            Assert.Equal([globex, _work], await ShelfLineOrgsAsync());
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task Precedence_LineOfAnAcmeCardWithAGlobexTerm_PartialRun_FollowsTheCard()
        {
            await StartAsync();
            Terms = new WorkTermMatcher(new Dictionary<string, string> { ["quarrymarker"] = "Globex" });
            var (globex, partial) =
                await TwoWorkShelvesAsync(
                    "# Notes\n\n- [B](shelfb/b.md) - the second\n- [A](shelfa/a.md) - the first\n");
            Assert.Equal([globex, _work], await ShelfLineOrgsAsync());

            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"),
                "# Notes\n\n- [B](shelfb/b.md) - the second\n- [A](shelfa/a.md) - the first, quarrymarker\n");
            await Importer().ImportAsync(partial, ChangeContext.Owner, None);

            Assert.Equal([globex, _work], await ShelfLineOrgsAsync());
        }
    }
}