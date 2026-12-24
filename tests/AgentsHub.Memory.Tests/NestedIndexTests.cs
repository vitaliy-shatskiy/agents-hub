using System.Text;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class NestedIndexTests
{
    private const string KitIndex =
        "# Kit\n\n- [Pump](pump.md) — the garden pump\n- [Hose](../hose.md) — one folder up\n";

    private static readonly CancellationToken None = CancellationToken.None;

    private static string Card(string name, string fact)
    {
        return $"---\nname: {name}\ndescription: The {name}\nmetadata:\n  type: project\n---\n\n{fact}\n";
    }

    private static Dictionary<string, string> Tree(string kitIndex = KitIndex)
    {
        return new Dictionary<string, string>
        {
            ["MEMORY.md"] = BackFlowHost.Index + "- [Kit](kit/INDEX.md) — the garden kit\n",
            ["kettle.md"] = BackFlowHost.Kettle,
            ["hose.md"] = Card("hose", "The hose is green."),
            ["kit/INDEX.md"] = kitIndex,
            ["kit/pump.md"] = Card("pump", "The pump runs on Sundays."),
            ["kit/loose.md"] = Card("loose", "A card no index lists.")
        };
    }

    private static string Lines(DirectoryRoundTrip trip)
    {
        return string.Join("; ", trip.Differences.Select(MemoryDirectories.Line).Concat(trip.Unreadable));
    }

    private static Task<long> OrgOfAsync(BackFlowHost h, string name)
    {
        var real = RealPaths.Resolve(h.PathOf(name));
        return h.ReadAsync(db => db.Cards.Where(c => c.RealPath == real).Select(c => c.OrgId).SingleAsync());
    }

    [Fact]
    public async Task NestedIndex_IsNoCard_ItsEntriesIndexTheCardsOfItsFolder()
    {
        await using var h = await BackFlowHost.CreateAsync(Tree());

        var r = await h.ImportAsync();

        Assert.Equal(4, r.Cards);
        Assert.DoesNotContain(await h.ReadAsync(db => db.Cards.Select(c => c.RealPath).ToListAsync()),
            p => p.EndsWith("INDEX.md", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(r.UntypedCards, p => p.EndsWith("INDEX.md", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["kit/loose.md"], r.Unindexed.Select(u => u.File));
    }

    [Fact]
    public async Task NestedIndex_RoundTripsByteForByte_AnEditIsAnIndexDifference_AGoneOneIsNamed()
    {
        await using var h = await BackFlowHost.CreateAsync(Tree());

        void Write(string text)
        {
            File.WriteAllBytes(h.PathOf("kit/INDEX.md"),
            [
                .. Encoding.UTF8.GetPreamble(),
                .. Encoding.UTF8.GetBytes(text.TrimEnd('\n').Replace("\n", "\r\n", StringComparison.Ordinal))
            ]);
        }

        Write(KitIndex);
        await h.ImportAsync();

        var trip = await h.Directories.RoundTripAsync(h.Root, None);
        Assert.True(trip.IsClean, Lines(trip));
        Assert.Equal(6, trip.Files); // four cards, MEMORY.md and kit/INDEX.md

        Write(KitIndex.Replace("one folder up", "one folder higher", StringComparison.Ordinal) +
              "- [Loose](loose.md) — now listed\n");
        trip = await h.Directories.RoundTripAsync(h.Root, None);
        var d = Assert.Single(trip.Differences);
        Assert.Equal(("INDEX.md", 4, "text"), (Path.GetFileName(d.Path), d.Difference!.Line, d.Difference.Reason));

        var r = await h.ImportAsync();
        Assert.Empty(r.Unindexed);
        trip = await h.Directories.RoundTripAsync(h.Root, None);
        Assert.True(trip.IsClean, Lines(trip));

        File.Delete(h.PathOf("kit/INDEX.md"));
        d = Assert.Single((await h.Directories.RoundTripAsync(h.Root, None)).Differences);
        Assert.Equal(("INDEX.md", "the index is gone and the hub still holds its lines"),
            (Path.GetFileName(d.Path), d.Difference!.Reason));

        r = await h.ImportAsync();
        Assert.Equal(["hose.md", "kit/loose.md", "kit/pump.md"], r.Unindexed.Select(u => u.File));
        trip = await h.Directories.RoundTripAsync(h.Root, None);
        Assert.True(trip.IsClean, Lines(trip));
        Assert.Equal(5, trip.Files);
    }

    [Fact]
    public async Task NestedIndex_ANewOneTheHubDoesNotHold_RefusesTheRoundTrip()
    {
        await using var h = await BackFlowHost.CreateAsync(Tree());
        await h.ImportAsync();
        Directory.CreateDirectory(h.PathOf("shed"));
        File.WriteAllText(h.PathOf("shed/INDEX.md"), "- [Pump](../kit/pump.md) — the pump again\n");

        var trip = await h.Directories.RoundTripAsync(h.Root, None);

        var d = Assert.Single(trip.Differences);
        Assert.Contains(Path.Combine("shed", "INDEX.md") + ": the index is not in the hub", d.Path,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CardOfAnOlderImport_WhoseFileIsNowAnIndex_RetiresAsNowAnIndex_NotGone_NoConflict()
    {
        var tree = Tree();
        tree.Remove("kit/INDEX.md");
        tree["kit/old.md"] = KitIndex;
        await using var h = await BackFlowHost.CreateAsync(tree);
        await h.ImportAsync();
        var oldReal = RealPaths.Resolve(h.PathOf("kit/old.md"));
        File.Move(h.PathOf("kit/old.md"), h.PathOf("kit/INDEX.md"));
        var real = RealPaths.Resolve(h.PathOf("kit/INDEX.md"));
        await h.Db.Writer.WriteAsync(ChangeContext.Owner, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var card = await db.Cards.SingleAsync(c => c.RealPath == oldReal, ct);
            card.RealPath = real;
            foreach (var v in await db.CardVisibilities.Where(v => v.CardId == card.Id).ToListAsync(ct))
                v.FileName = "kit/INDEX.md";
            await db.SaveChangesAsync(ct);
            return 0;
        }, None);

        Assert.Empty((await h.Importer.VerifyAsync(h.Options, None)).GoneCards);
        var r = await h.ImportAsync();

        Assert.Empty(r.GoneCards);
        Assert.Equal([real], r.NowIndexes);
        Assert.Empty(r.Conflicts);
        Assert.Equal(0, await h.ReadAsync(db => db.Conflicts.CountAsync()));
        var facts = await h.ReadAsync(db => (from c in db.Cards
                                             where c.RealPath == real
                                             join cf in db.CardFacts on c.Id equals cf.CardId
                                             join f in db.Facts on cf.FactId equals f.Id
                                             select f).ToListAsync());
        Assert.NotEmpty(facts);
        Assert.All(facts,
            f => Assert.Equal((true, MemoryImporter.NowAnIndex), (f.ValidTo is not null, f.RetireReason)));
        var trip = await h.Directories.RoundTripAsync(h.Root, None);
        Assert.True(trip.IsClean, Lines(trip));
    }

    [Fact]
    public async Task NestedIndex_ThatCannotBeRead_StaysAsItWas_ReportedOnce()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("an exclusive open locks a file on Windows only");
        await using var h = await BackFlowHost.CreateAsync(Tree());
        await h.ImportAsync();
        using (new FileStream(h.PathOf("kit/INDEX.md"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var r = await h.ImportAsync();
            Assert.Single(r.Unreadable, u => u.Path.EndsWith("INDEX.md", StringComparison.Ordinal));
            var trip = await h.Directories.RoundTripAsync(h.Root, None);
            Assert.Single(trip.Unreadable, u => u.Contains("INDEX.md", StringComparison.Ordinal));
            Assert.DoesNotContain(trip.Differences, d => d.Path.Contains("INDEX.md", StringComparison.Ordinal));
        }

        Assert.Equal(4,
            await h.ReadAsync(db => db.IndexLines.CountAsync(l => !l.IsRemoved && l.IndexName == "kit/INDEX.md")));
        Assert.False((await h.ReadAsync(db => db.NestedIndexes.SingleAsync())).IsRemoved);
        Assert.True((await h.Directories.RoundTripAsync(h.Root, None)).IsClean);
    }

    [Fact]
    public async Task NestedIndex_AnEntryThatLeavesTheRoot_ListsNothing()
    {
        await using var h =
            await BackFlowHost.CreateAsync(Tree(KitIndex.Replace("../hose.md", "../../hose.md",
                StringComparison.Ordinal)));

        var r = await h.ImportAsync();

        Assert.Equal(["hose.md", "kit/loose.md"], r.Unindexed.Select(u => u.File));
        Assert.True((await h.Directories.RoundTripAsync(h.Root, None)).IsClean);
    }

    [Fact]
    public async Task NestedIndex_RemovedThenBack_ItsRowRevives_RoundTripClean()
    {
        await using var h = await BackFlowHost.CreateAsync(Tree());
        await h.ImportAsync();
        File.Delete(h.PathOf("kit/INDEX.md"));
        await h.ImportAsync();
        Assert.True((await h.ReadAsync(db => db.NestedIndexes.SingleAsync())).IsRemoved);

        File.WriteAllText(h.PathOf("kit/INDEX.md"), KitIndex);
        var r = await h.ImportAsync();

        Assert.False((await h.ReadAsync(db => db.NestedIndexes.SingleAsync())).IsRemoved);
        Assert.Equal(["kit/loose.md"], r.Unindexed.Select(u => u.File));
        var trip = await h.Directories.RoundTripAsync(h.Root, None);
        Assert.True(trip.IsClean, Lines(trip));
    }

    [Fact]
    public async Task NestedIndex_ItsLineIsCardText_AWorkTermThereMakesTheListedCardWork()
    {
        await using var h = await BackFlowHost.CreateAsync(
            Tree(KitIndex.Replace("the garden pump", "the Contoso pump", StringComparison.Ordinal)),
            terms: new Dictionary<string, string> { ["Contoso"] = "Acme" });

        await h.ImportAsync();

        Assert.Equal(h.Work, await OrgOfAsync(h, "kit/pump.md"));
        Assert.Equal(h.Personal, await OrgOfAsync(h, "hose.md"));
    }
}