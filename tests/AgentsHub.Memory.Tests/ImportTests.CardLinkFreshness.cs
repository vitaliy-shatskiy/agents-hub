using System.Diagnostics.CodeAnalysis;
using AgentsHub.Graph.Indexing;
using AgentsHub.Memory.Freshness;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    private async Task IndexCardsAsync()
    {
        var root = Directory.CreateTempSubdirectory("aghub-import-index-")
            .FullName; // empty: the cards are the import's, not the Indexer's files
        try
        {
            await new Indexer(_graph, _ubt, [],
                    [new FileFingerprinter(new NoCommits()), new CardFingerprinter(_db.Reader)],
                    [new FreshnessService(_memory)])
                .IndexAsync(new IndexRequest([new IndexRoot(root, _personal)]), ChangeContext.Hub, None);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    private async Task<(bool IsStale, string? Reason)> LinkingFactAsync(string text = "Related: [[kettle]]")
    {
        return await ReadAsync(async db =>
        {
            var fact = await db.Facts.SingleAsync(f => f.Text == text && f.ValidTo == null);
            return (fact.IsStale, fact.StaleReason);
        });
    }

    private async Task<long> LinkingFactIdAsync()
    {
        return await ReadAsync(db =>
            db.Facts.Where(f => f.Text == "Related: [[kettle]]" && f.ValidTo == null).Select(f => f.Id).SingleAsync());
    }

    private sealed class NoCommits : ICommitProbe
    {
        public Task<bool> ExistsAsync(string repoPath, string hash, CancellationToken ct)
        {
            return Task.FromResult(false);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class CardLinkFreshness : ImportTests
    {
        [Fact]
        public async Task FactLinkingACard_CardDeleted_FactStale_Gone()
        {
            await StartAsync();
            File.WriteAllText(Path.Combine(Personal, "a.md"), CardText("a", "Related: [[kettle]]"));
            var kettle = Path.Combine(Personal, "kettle.md");
            var key = Key(kettle);
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((false, null), await LinkingFactAsync());
            File.Delete(kettle);
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((true, $"{key} gone"), await LinkingFactAsync());
        }

        [Fact]
        public async Task FactLinkingACard_CardDeleted_TwoImportsBeforeIndex_FactStale_Gone()
        {
            await StartAsync();
            File.WriteAllText(Path.Combine(Personal, "a.md"), CardText("a", "Related: [[kettle]]"));
            var kettle = Path.Combine(Personal, "kettle.md");
            var key = Key(kettle);
            await ImportAsync();
            await IndexCardsAsync();
            File.Delete(kettle);
            await ImportAsync();
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((true, $"{key} gone"), await LinkingFactAsync());
        }

        [Fact]
        public async Task FactLinkingACard_CardDeleted_RepeatedImportsAndIndexes_ReasonOnce()
        {
            await StartAsync();
            File.WriteAllText(Path.Combine(Personal, "a.md"), CardText("a", "Related: [[kettle]]"));
            var kettle = Path.Combine(Personal, "kettle.md");
            var key = Key(kettle);
            await ImportAsync();
            await IndexCardsAsync();
            File.Delete(kettle);
            await ImportAsync();
            await ImportAsync();
            await ImportAsync();
            await IndexCardsAsync();
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((true, $"{key} gone"), await LinkingFactAsync());
        }

        [Fact]
        public async Task FactLinkingACard_CardDeletedAndBackBeforeIndex_FactStaysFresh()
        {
            await StartAsync();
            File.WriteAllText(Path.Combine(Personal, "a.md"), CardText("a", "Related: [[kettle]]"));
            var kettle = Path.Combine(Personal, "kettle.md");
            var text = File.ReadAllText(kettle);
            await ImportAsync();
            await IndexCardsAsync();
            File.Delete(kettle);
            await ImportAsync();
            File.WriteAllText(kettle, text);
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((false, null), await LinkingFactAsync());
        }

        [Fact]
        public async Task FactLinkingTwoCards_OneDeleted_FactStale_GoneForThatOne()
        {
            await StartAsync();
            const string text = "Related: [[kettle]] and [[commit-style]]";
            File.WriteAllText(Path.Combine(Personal, "a.md"), CardText("a", text));
            var kettle = Path.Combine(Personal, "kettle.md");
            var key = Key(kettle);
            await ImportAsync();
            await IndexCardsAsync();
            File.Delete(kettle);
            await ImportAsync();
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((true, $"{key} gone"), await LinkingFactAsync(text));
        }

        [Fact]
        public async Task FactLinkingACard_AlreadyStale_CardDeleted_KeepsBothReasons()
        {
            await StartAsync();
            File.WriteAllText(Path.Combine(Personal, "a.md"), CardText("a", "Related: [[kettle]]"));
            var kettle = Path.Combine(Personal, "kettle.md");
            var key = Key(kettle);
            await ImportAsync();
            await IndexCardsAsync();
            await _memory.MarkStaleAsync([await LinkingFactIdAsync()], "check failed", ChangeContext.Hub, None);
            File.Delete(kettle);
            await ImportAsync();
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((true, $"check failed\n{key} gone"), await LinkingFactAsync());
        }

        [Fact]
        public async Task FactLinkingOneOfTwoCardsOfASlug_BothDeleted_EachFactStale_GoneForItsOwn()
        {
            await StartAsync();
            var kettle = Path.Combine(Personal, "kettle.md");
            var other = Path.Combine(Personal, "notes", "kettle.md");
            File.Copy(kettle, other);
            File.WriteAllText(Path.Combine(Personal, "a.md"), CardText("a", "Related: [[kettle]]"));
            File.WriteAllText(Path.Combine(Personal, "notes", "b.md"), CardText("b", "Also: [[kettle]]"));
            var (key, otherKey) = (Key(kettle), Key(other));
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((false, null), await LinkingFactAsync());
            Assert.Equal((false, null), await LinkingFactAsync("Also: [[kettle]]"));
            File.Delete(kettle);
            File.Delete(other);
            await ImportAsync();
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((true, $"{key} gone"), await LinkingFactAsync());
            Assert.Equal((true, $"{otherKey} gone"), await LinkingFactAsync("Also: [[kettle]]"));
        }

        [Fact]
        public async Task FactLinkingAMovedCard_CardDeleted_FactStale_Gone()
        {
            await StartAsync();
            await ImportAsync();
            var moved = Path.Combine(Personal, "notes", "kettle.md");
            File.Move(Path.Combine(Personal, "kettle.md"), moved);
            File.WriteAllText(Path.Combine(Personal, "a.md"), CardText("a", "Related: [[kettle]]"));
            var key = Key(moved);
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((false, null), await LinkingFactAsync());
            File.Delete(moved);
            await ImportAsync();
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((true, $"{key} gone"), await LinkingFactAsync());
        }

        [Fact]
        public async Task FactLinkingACard_CardEdited_FactStaysFresh()
        {
            await StartAsync();
            File.WriteAllText(Path.Combine(Personal, "a.md"), CardText("a", "Related: [[kettle]]"));
            await ImportAsync();
            await IndexCardsAsync();
            File.AppendAllText(Path.Combine(Personal, "kettle.md"), "\nIt is also used for tea.\n");
            await ImportAsync();
            await IndexCardsAsync();
            Assert.Equal((false, null), await LinkingFactAsync());
        }
    }
}