using System.Security.Cryptography;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Memory.Tests.Fixtures;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class CardFileTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static async Task<BackFlowHost> FixtureHostAsync(params string[] names)
    {
        var h = await BackFlowHost.CreateAsync(new Dictionary<string, string>());
        foreach (var name in names)
            File.Copy(Path.Combine(FixtureFiles.Directory, name), h.PathOf(name));
        await h.ImportAsync();
        return h;
    }

    private static MemoryCards Cards(BackFlowHost h)
    {
        return new MemoryCards(h.Db.Reader, h.Ubt, h.Memory);
    }

    private static Task<long> CardIdAsync(BackFlowHost h, string path)
    {
        var real = RealPaths.Resolve(path);
        return h.ReadAsync(db => db.Cards.Where(c => c.RealPath == real).Select(c => c.Id).SingleAsync());
    }

    private static string Sha(byte[] bytes)
    {
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    [Theory]
    [InlineData("bom.md")]
    [InlineData("plain-crlf.md")]
    [InlineData("mixed-endings.md")]
    [InlineData("no-final-newline.md")]
    [InlineData("plain-lf.md")]
    public async Task CardFile_ByteIdenticalToDisk(string fixture)
    {
        await using var h = await FixtureHostAsync(fixture);
        var view = await Cards(h).CardFileAsync(await CardIdAsync(h, h.PathOf(fixture)), OrgScope.PersonalOnly, None);
        var disk = File.ReadAllBytes(h.PathOf(fixture));
        Assert.Equal(disk, view.Bytes);
        Assert.Equal(Sha(disk), view.Sha256);
        Assert.Equal((disk.LongLength, false, false, (string?)null),
            (view.Size, view.TooLarge, view.Missing, view.Unreadable));
        Assert.Equal(disk.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]), view.HasBom);
        Assert.Equal(disk.Length > 0 && disk[^1] == (byte)'\n', view.EndsWithNewline);
        Assert.Equal(fixture != "mixed-endings.md", view.Equal);
    }

    [Fact]
    public async Task CardFile_ReadsOnce_HashIsOfTheBytesSent()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var cards = Cards(h);
        var calls = 0;
        cards.ReadFile = _ =>
            ++calls == 1 ? new FileRead("A"u8.ToArray(), false, null) : new FileRead("B"u8.ToArray(), false, null);
        var view = await cards.CardFileAsync(await CardIdAsync(h, h.PathOf("kettle.md")), OrgScope.PersonalOnly, None);
        Assert.Equal(1, calls);
        Assert.Equal("A"u8.ToArray(), view.Bytes);
        Assert.Equal(Sha("A"u8.ToArray()), view.Sha256);
        Assert.Equal(1, view.Size);
    }

    [Fact]
    public async Task CardFile_EqualMatchesRoundTrip()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var id = await CardIdAsync(h, h.PathOf("kettle.md"));
        var view = await Cards(h).CardFileAsync(id, OrgScope.PersonalOnly, None);
        var trip = await h.Directories.RoundTripAsync(h.Root, None);
        Assert.True(view.Equal);
        Assert.Null(view.FirstDifference);
        Assert.DoesNotContain(trip.Differences, d => d.Path.EndsWith("kettle.md", StringComparison.Ordinal));
        Assert.Equal(BackFlowHost.Kettle, view.Rendered);

        File.WriteAllText(h.PathOf("kettle.md"),
            BackFlowHost.Kettle.Replace("Never boil it dry.", "Never let it boil dry.", StringComparison.Ordinal));
        view = await Cards(h).CardFileAsync(id, OrgScope.PersonalOnly, None);
        trip = await h.Directories.RoundTripAsync(h.Root, None);
        Assert.False(view.Equal);
        Assert.Equal((14, "text"), (view.FirstDifference!.Line, view.FirstDifference.Reason));
        Assert.Contains(trip.Differences,
            d => d.Path.EndsWith("kettle.md", StringComparison.Ordinal) && d.Difference!.Line == 14);
    }

    [Fact]
    public async Task CardFile_OverCap_HashOnly()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var big = new byte[MemoryCards.MaxBytes + 1];
        Array.Fill(big, (byte)'a');
        File.WriteAllBytes(h.PathOf("kettle.md"), big);
        var view = await Cards(h)
            .CardFileAsync(await CardIdAsync(h, h.PathOf("kettle.md")), OrgScope.PersonalOnly, None);
        Assert.Null(view.Bytes);
        Assert.True(view.TooLarge);
        Assert.Equal((Sha(big), (long)big.Length), (view.Sha256, view.Size));
        Assert.False(view.Equal);
    }

    [Fact]
    public async Task CardFile_Missing_SaysSo()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var id = await CardIdAsync(h, h.PathOf("kettle.md"));
        File.Delete(h.PathOf("kettle.md"));
        var view = await Cards(h).CardFileAsync(id, OrgScope.PersonalOnly, None);
        Assert.Equal((true, (byte[]?)null, (string?)null, 0L, false),
            (view.Missing, view.Bytes, view.Sha256, view.Size, view.Equal));
        Assert.Null(view.Unreadable);
        Assert.Contains("missing", view.FirstDifference!.Reason, StringComparison.Ordinal);
        Assert.Equal(BackFlowHost.Kettle, view.Rendered);
    }

    [Fact]
    public async Task CardFile_OtherScope_NotFound()
    {
        await using var h = await BackFlowHost.CreateAsync(secondRoot: true, secondOrg: "Acme");
        File.WriteAllText(Path.Combine(h.Other, "vpn.md"), "The VPN needs the second factor.\n");
        await h.ImportAsync();
        var work = await CardIdAsync(h, Path.Combine(h.Other, "vpn.md"));
        await Assert.ThrowsAsync<NotFoundException>(() => Cards(h).CardFileAsync(work, OrgScope.PersonalOnly, None));
        Assert.Equal(work, (await Cards(h).CardFileAsync(work, OrgScope.Organisation(h.Work), None)).CardId);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            Cards(h).CardFileAsync(work + 1000, OrgScope.Organisation(h.Work), None));
        var (personal, _) = await Cards(h).CardsAsync(OrgScope.PersonalOnly, None);
        Assert.DoesNotContain(personal, c => c.Id == work);
    }

    [Fact]
    public async Task CardFile_SpansCoverEveryFactLine()
    {
        await using var h = await FixtureHostAsync("why-how.md");
        var id = await CardIdAsync(h, h.PathOf("why-how.md"));
        var view = await Cards(h).CardFileAsync(id, OrgScope.PersonalOnly, None);
        Assert.True(view.Equal);
        var ordinals = await h.ReadAsync(db =>
            db.CardFacts.Where(x => x.CardId == id && !x.IsRemoved).ToDictionaryAsync(x => x.FactId, x => x.Ordinal));
        var cut = FixtureFiles.Cut("why-how.md").Facts.ToDictionary(f => f.Ordinal);
        Assert.Equal(cut.Count, view.Spans.Count);
        Assert.Contains(cut.Values, f => f.Why is not null);
        foreach (var span in view.Spans)
        {
            var source = cut[ordinals[span.FactId]].SourceLines;
            Assert.Equal((source.Min(), source.Max()), (span.FirstLine, span.LastLine));
        }

        var ordered = view.Spans.OrderBy(s => s.FirstLine).ToList();
        for (var i = 1; i < ordered.Count; i++)
            Assert.True(ordered[i].FirstLine > ordered[i - 1].LastLine, $"spans {i - 1} and {i} overlap");
    }

    [Fact]
    public async Task Cards_Differs_ByBytes_EvenAfterTheBackFlowRead()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        File.WriteAllText(h.PathOf("kettle.md"),
            BackFlowHost.Kettle.Replace("# Kettle\n", "# Kettle\r\n", StringComparison.Ordinal));
        await h.ChangedAsync("kettle.md");
        var real = RealPaths.Resolve(h.PathOf("kettle.md"));
        Assert.Equal(BackFlowHost.Hash(h.PathOf("kettle.md")),
            await h.ReadAsync(db => db.Cards.Where(c => c.RealPath == real).Select(c => c.ContentHash).SingleAsync()));
        var (cards, total) = await Cards(h).CardsAsync(OrgScope.PersonalOnly, None);
        Assert.Equal(1, total);
        Assert.True(Assert.Single(cards).Differs);
    }

    [Fact]
    public async Task Cards_EqualRendering_NotDiffers()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var (cards, total) = await Cards(h).CardsAsync(OrgScope.PersonalOnly, None);
        var card = Assert.Single(cards);
        Assert.Equal((1, "kettle", false, CardOwnerKind.File, (long?)h.Personal),
            (total, card.Slug, card.Differs, card.Owner, (long?)card.OrgId));
        Assert.NotNull(card.DirectoryId);
        Assert.Equal("The kettle", card.Description);
        File.Delete(h.PathOf("kettle.md"));
        Assert.True(Assert.Single((await Cards(h).CardsAsync(OrgScope.PersonalOnly, None)).Cards).Differs);
    }

    [Fact]
    public void DirectorySeen_SameAsTheRpcRule()
    {
        // the rule of MemoryGrpcService.ScopedDirectoriesAsync: personal 1, work 2 (project 20) and 3
        var personal = new HashSet<long> { 1 };

        bool Seen(OrgScope scope, long org, long? project, long? projectOrg = null)
        {
            return MemoryScopes.DirectorySeen(scope, org, project, personal, projectOrg);
        }

        Assert.True(Seen(OrgScope.PersonalOnly, 1, null));
        Assert.True(Seen(OrgScope.PersonalOnly, 1, 10));
        Assert.False(Seen(OrgScope.PersonalOnly, 2, null));
        Assert.False(Seen(OrgScope.PersonalOnly, 2, 20));
        Assert.True(Seen(OrgScope.Project(20), 2, 20, 2));
        Assert.True(Seen(OrgScope.Project(20), 2, null, 2));
        Assert.True(Seen(OrgScope.Project(20), 1, null, 2));
        Assert.False(Seen(OrgScope.Project(20), 2, 21, 2));
        Assert.False(Seen(OrgScope.Project(20), 3, null, 2));
        Assert.True(Seen(OrgScope.Organisation(2), 2, 20));
        Assert.True(Seen(OrgScope.Organisation(2), 2, null));
        Assert.False(Seen(OrgScope.Organisation(2), 1, null));
        Assert.False(Seen(OrgScope.Organisation(2), 3, null));
        Assert.True(Seen(OrgScope.Organisation(1), 1, null));
    }

    [Fact]
    public async Task Cards_CountsLiveAndStale()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await h.Memory.MarkStaleAsync([await h.FactIdAsync("Fill it to the line before boiling.")], "check failed",
            ChangeContext.Hub, None);
        var card = Assert.Single((await Cards(h).CardsAsync(OrgScope.PersonalOnly, None)).Cards);
        Assert.Equal((3, 1), (card.Facts, card.Stale));
        const string heading = "# Kettle\n";
        File.WriteAllText(h.PathOf("kettle.md"),
            BackFlowHost.Kettle[..(BackFlowHost.Kettle.IndexOf(heading, StringComparison.Ordinal) + heading.Length)]);
        await h.ChangedAsync("kettle.md");
        Assert.Empty(await h.FactsAsync("kettle.md"));
        card = Assert.Single((await Cards(h).CardsAsync(OrgScope.PersonalOnly, None)).Cards);
        Assert.Equal((0, 0), (card.Facts, card.Stale));
        Assert.Empty((await Cards(h).CardsAsync(OrgScope.Organisation(h.Work), None)).Cards);
    }

    private static Task ShowInCardAsync(BackFlowHost h, long cardId, long factId)
    {
        return h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var next = await db.CardFacts.Where(x => x.CardId == cardId).MaxAsync(x => x.Ordinal, ct) + 1;
            var fact = await db.Facts.SingleAsync(f => f.Id == factId, ct);
            db.CardFacts.Add(new CardFact
            { CardId = cardId, FactId = factId, OrgId = fact.OrgId, Ordinal = next });
            return await db.SaveChangesAsync(ct);
        }, None);
    }

    [Fact]
    public async Task Cards_FactShownTwice_CountedOnce_OneSpan()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var id = await CardIdAsync(h, h.PathOf("kettle.md"));
        var dry = await h.FactIdAsync("Never boil it dry.");
        await ShowInCardAsync(h, id, dry);
        var card = Assert.Single((await Cards(h).CardsAsync(OrgScope.PersonalOnly, None)).Cards);
        Assert.Equal(3, card.Facts);
        var view = await Cards(h).CardFileAsync(id, OrgScope.PersonalOnly, None);
        Assert.Equal(3, view.Spans.Count);
        Assert.Equal(3, view.Spans.Select(s => s.FactId).Distinct().Count());
        Assert.Equal((14, 14),
            (view.Spans.Single(s => s.FactId == dry).FirstLine, view.Spans.Single(s => s.FactId == dry).LastLine));
    }

    [Fact]
    // a card with a fact the scope does not see is not the scope's: its file holds that fact's words
    public async Task Cards_AFactTheScopeDoesNotSee_CardHidden()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var id = await CardIdAsync(h, h.PathOf("kettle.md"));
        var before = Assert.Single((await Cards(h).CardsAsync(OrgScope.PersonalOnly, None)).Cards);
        Assert.Equal((3, 0), (before.Facts, before.Stale));
        var work = await h.Memory.AddFactAsync(
            new NewFact(h.Work, null, FactType.Feedback, "The office kettle is descaled on Fridays."),
            ChangeContext.Owner, None);
        await h.Memory.MarkStaleAsync([work.Id], "check failed", ChangeContext.Hub, None);
        await ShowInCardAsync(h, id, work.Id);
        foreach (var scope in new[] { OrgScope.PersonalOnly, OrgScope.Organisation(h.Work) })
        {
            Assert.Empty((await Cards(h).CardsAsync(scope, None)).Cards);
            await Assert.ThrowsAsync<NotFoundException>(() => Cards(h).CardFileAsync(id, scope, None));
        }
    }
}