using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

/// <summary>A change the hub made to a card it owns that the file never carried is a conflict on every path that takes the file's version in. A card is the hub's only while every directory that shows it is flipped.</summary>
public sealed class BackFlowConflictTests
{
    /// <summary>Mixed line endings: a card the renderer cannot reproduce byte for byte, so the hub never writes it.</summary>
    private const string Tea =
        "---\r\nname: tea\r\ndescription: Tea\r\nmetadata:\r\n  type: user\r\n---\n\nThe owner drinks green tea.\n";

    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Agent = new("s-1", null, null, "claude", null);

    private static async Task<BackFlowHost> FlippedAsync()
    {
        var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        return h;
    }

    private static async Task<FactView> AddUnwrittenAsync(BackFlowHost h, string text)
    {
        var real = (await h.ReadAsync(db => db.Cards.SingleAsync(c => c.RealPath.EndsWith("kettle.md")))).RealPath;
        var added = await h.Memory.AddFactAsync(new NewFact(h.Personal, null, FactType.Feedback, text, Card: real),
            Agent, None);
        Assert.Contains("never reproduced",
            Assert.Single(await h.Directories.WriteCardsAsync([real], ChangeContext.Hub, None)).Reason,
            StringComparison.Ordinal);
        return added;
    }

    private static async Task MixKettleAsync(BackFlowHost h)
    {
        var mixed = BackFlowHost.Kettle.Replace("\n", "\r\n", StringComparison.Ordinal)
            .Replace("# Kettle\r\n", "# Kettle\n", StringComparison.Ordinal);
        File.WriteAllText(h.PathOf("kettle.md"), mixed);
        await h.ChangedAsync("kettle.md");
    }

    [Fact]
    public async Task HubAddedFact_CardWithoutHeldContent_FileEdit_ConflictRecorded_NeverSuperseded()
    {
        await using var h = await FlippedAsync();
        File.WriteAllText(h.PathOf("tea.md"), Tea);
        await h.ChangedAsync("tea.md");
        var real = (await h.ReadAsync(db => db.Cards.SingleAsync(c => c.RealPath.EndsWith("tea.md")))).RealPath;
        var added = await h.Memory.AddFactAsync(
            new NewFact(h.Personal, null, FactType.User, "The owner likes it hot.", Card: real), Agent, None);
        await h.Memory.MarkStaleAsync([added.Id], "the kettle was replaced", ChangeContext.Hub, None);
        Assert.Contains("never reproduced",
            Assert.Single(await h.Directories.WriteCardsAsync([real], ChangeContext.Hub, None)).Reason,
            StringComparison.Ordinal);
        var edited = Tea + "\nThe owner drinks it at noon.\n";
        File.WriteAllText(h.PathOf("tea.md"), edited);

        var r = await h.ChangedAsync("tea.md");

        var notice = Assert.Single(r.Conflicts);
        Assert.StartsWith(added.DisplayId + ": " + FileConflict.FileEditApplied, notice, StringComparison.Ordinal);
        var conflict = Assert.Single(await h.Directories.ConflictsAsync(h.Root, [h.Personal, h.Work], None));
        Assert.Equal((added.DisplayId, "The owner likes it hot.", (string?)null, ""),
            (conflict.HubFact, conflict.HubText, conflict.FileFact, conflict.FileText));
        Assert.NotNull((await h.Memory.GetFactAsync(new FactRef(added.Id), None)).ValidTo);
        var noon = await h.ReadAsync(db => db.Facts.SingleAsync(f => f.Text == "The owner drinks it at noon."));
        Assert.Equal(((long?)null, false), (noon.SupersedesId, noon.IsStale));
        Assert.Equal(["The owner drinks green tea.", "The owner drinks it at noon."],
            (await h.FactsAsync("tea.md")).Select(f => f.Text));
        Assert.Equal(edited, File.ReadAllText(h.PathOf("tea.md")));
    }

    [Fact]
    public async Task HubAddedFact_ThenWrittenIntoTheFile_RemovedByAnEdit_NoConflict()
    {
        await using var h = await FlippedAsync();
        var real = (await h.ReadAsync(db => db.Cards.SingleAsync())).RealPath;
        var added = await h.Memory.AddFactAsync(
            new NewFact(h.Personal, null, FactType.Feedback, "Unplug it after use.", Card: real), Agent, None);
        Assert.Empty(await h.Directories.WriteCardsAsync([real], ChangeContext.Hub, None));
        Assert.Contains("Unplug it after use.", File.ReadAllText(h.PathOf("kettle.md")), StringComparison.Ordinal);
        File.WriteAllText(h.PathOf("kettle.md"), BackFlowHost.Kettle);
        var r = await h.ChangedAsync("kettle.md");
        Assert.Empty(r.Conflicts);
        Assert.NotNull((await h.Memory.GetFactAsync(new FactRef(added.Id), None)).ValidTo);
    }

    [Fact]
    public async Task OwnersImport_OverAFlippedDirectory_PendingHubFact_IsAConflict()
    {
        await using var h = await FlippedAsync();
        await MixKettleAsync(h);
        var added = await AddUnwrittenAsync(h, "Unplug it after use.");
        File.WriteAllText(h.PathOf("kettle.md"),
            File.ReadAllText(h.PathOf("kettle.md")) + "\r\nKeep the lid closed.\r\n");

        var report = await h.ImportAsync();

        var c = Assert.Single(report.Conflicts);
        Assert.StartsWith(added.DisplayId + ": " + FileConflict.FileEditApplied, c.Notice, StringComparison.Ordinal);
        Assert.Equal("Unplug it after use.",
            Assert.Single(await h.Directories.ConflictsAsync(h.Root, [h.Personal], None)).HubText);
        Assert.NotNull((await h.Memory.GetFactAsync(new FactRef(added.Id), None)).ValidTo);
    }

    [Fact]
    public async Task OwnersImport_UnchangedFile_PendingHubFactStays()
    {
        await using var h = await FlippedAsync();
        await MixKettleAsync(h);
        var added = await AddUnwrittenAsync(h, "Unplug it after use.");
        var report = await h.ImportAsync();
        Assert.Empty(report.Conflicts);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(added.Id), None)).ValidTo);
        Assert.Contains("Unplug it after use.", (await h.FactsAsync("kettle.md")).Select(f => f.Text));
    }

    [Fact]
    public async Task DeletedCardFile_WithAPendingHubFact_IsAConflict()
    {
        await using var h = await FlippedAsync();
        await MixKettleAsync(h);
        var added = await AddUnwrittenAsync(h, "Unplug it after use.");
        File.Delete(h.PathOf("kettle.md"));
        var r = await h.ChangedAsync("kettle.md");
        Assert.StartsWith(added.DisplayId + ": " + FileConflict.FileEditApplied, Assert.Single(r.Conflicts),
            StringComparison.Ordinal);
        Assert.NotNull((await h.Memory.GetFactAsync(new FactRef(added.Id), None)).ValidTo);
    }

    [Fact]
    public async Task CardFileNowAnIndex_WithAPendingHubFact_IsAConflict()
    {
        await using var h = await FlippedAsync();
        await MixKettleAsync(h);
        var added = await AddUnwrittenAsync(h, "Unplug it after use.");
        var oldReal = RealPaths.Resolve(h.PathOf("kettle.md"));
        Directory.CreateDirectory(h.PathOf("kit"));
        File.Move(h.PathOf("kettle.md"), h.PathOf("kit/INDEX.md"));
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

        var r = await h.ImportAsync();

        Assert.Equal([real], r.NowIndexes);
        Assert.Empty(r.GoneCards);
        Assert.StartsWith(added.DisplayId + ": " + FileConflict.FileEditApplied, Assert.Single(r.Conflicts).Notice,
            StringComparison.Ordinal);
        Assert.Equal("Unplug it after use.", (await h.ReadAsync(db => db.Conflicts.SingleAsync())).HubText);
        Assert.Equal(MemoryImporter.NowAnIndex,
            (await h.Memory.GetFactAsync(new FactRef(added.Id), None)).RetireReason);
    }

    [Fact]
    public async Task HubRetiredFact_FileEditKeepsIt_IsAConflict()
    {
        await using var h = await FlippedAsync();
        await MixKettleAsync(h);
        var dry = await h.FactIdAsync("Never boil it dry.");
        await h.Memory.RetireFactAsync(new FactRef(dry), null, Agent, None);
        File.WriteAllText(h.PathOf("kettle.md"),
            File.ReadAllText(h.PathOf("kettle.md")) + "\r\nKeep the lid closed.\r\n");
        var r = await h.ChangedAsync("kettle.md");
        Assert.EndsWith("the hub had retired this fact; the edited file keeps it", Assert.Single(r.Conflicts),
            StringComparison.Ordinal);
        Assert.Contains("Never boil it dry.", (await h.FactsAsync("kettle.md")).Select(f => f.Text));
    }

    [Fact]
    public async Task CardShownByAShadowDirectoryToo_IsTheFiles_NoHubFactRetired_NoWrite_NoHubEdit()
    {
        await using var h = await BackFlowHost.CreateAsync(secondRoot: true);
        if (!BackFlowHost.TryLink(Path.Combine(h.Other, "kettle.md"), h.PathOf("kettle.md")))
            Assert.Skip("symbolic links cannot be created here");
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        await h.Directories.FlipAsync(h.Other, ChangeContext.Owner, None);
        var real = (await h.ReadAsync(db => db.Cards.SingleAsync())).RealPath;
        await MixKettleAsync(h);
        var added = await AddUnwrittenAsync(h, "Unplug it after use.");
        await h.Directories.UnflipAsync(h.Other, ChangeContext.Owner, None);
        var dry = await h.FactIdAsync("Never boil it dry.");
        var fact = await h.Memory.GetFactAsync(new FactRef(dry), None);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.UpdateFactAsync(new FactRef(dry), new FactPatch("Never let it boil dry."), fact.Revision,
                ChangeContext.Hub, None));
        Assert.Equal(new CardWrite(real, false, null),
            await h.Generator.WriteCardAsync((await h.ReadAsync(db => db.Cards.SingleAsync())).Id, ChangeContext.Hub,
                None));
        File.WriteAllText(h.PathOf("kettle.md"),
            File.ReadAllText(h.PathOf("kettle.md")) + "\r\nKeep the lid closed.\r\n");
        var r = await h.ChangedAsync("kettle.md");
        Assert.Empty(r.Conflicts);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(added.Id), None)).ValidTo);
        Assert.DoesNotContain("Unplug it after use.", (await h.FactsAsync("kettle.md")).Select(f => f.Text));
    }

    [Fact]
    public async Task Report_Conflicts_NameFactsByIdOnly()
    {
        await using var h = await FlippedAsync();
        await MixKettleAsync(h);
        await AddUnwrittenAsync(h, "Unplug it after use.");
        File.WriteAllText(h.PathOf("kettle.md"),
            File.ReadAllText(h.PathOf("kettle.md")) + "\r\nKeep the lid closed.\r\n");
        var report = await h.ImportAsync();
        Assert.All(report.Conflicts, c => Assert.DoesNotContain("Unplug", c.Notice, StringComparison.Ordinal));
    }
}