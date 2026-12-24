using System.Diagnostics;
using System.Text.Json.Nodes;
using AgentsHub.Memory;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>One page of the fact list reads its rows in a bounded number of batches, never one read per row.</summary>
public sealed class GraphqlFactPageTests
{
    [Fact]
    public async Task FactsPage_NoNPlusOne()
    {
        await using var h = await MemoryHub.StartAsync("bom.md");
        await FlipEveryDirectoryAsync(h);
        // the list runs newest first (updatedAt, then id) and a supersede moves the original to its own moment: the loose facts first, then
        // eight supersedes, the carded facts, and the last supersede, each phase a moment later - one superseded fact in rows 1-30, nine in
        // rows 1-100, so a read per successor shows as more reads on the larger page
        var loose = await AddAsync(h, "DM", 45);
        var reworded = loose.Where((_, i) => i % 5 == 0).ToList();

        async Task SupersedeAsync(IEnumerable<FactView> facts)
        {
            h.Hub.Time.Advance(TimeSpan.FromSeconds(1));
            foreach (var f in facts)
                await MemoryOf(h).UpdateFactAsync(new FactRef(f.Id), new FactPatch(f.Text + " (reworded)"), f.Revision,
                    ChangeContext.Owner, Ct);
            h.Hub.Time.Advance(TimeSpan.FromSeconds(1));
        }

        await SupersedeAsync(reworded.Skip(1));
        var carded = await AddAsync(h, "DM", 60, card: "with-bom");
        await SupersedeAsync(reworded.Take(1));
        // open conflicts on every fifth fact: the conflict loader has work on every page
        var card = await CardRowAsync(h, "with-bom");
        foreach (var f in carded.Where((_, i) => i % 5 == 0))
            await SeedConflictAsync(h, f.OrgId, card, f.Id, null);
        // and on the reworded ones with another fact as the file's side: the conflict loader reads those sides' rows too
        foreach (var f in reworded)
            await SeedConflictAsync(h, f.OrgId, card, f.Id, carded[1].Id);
        using var reads = new ReadTransactions(h.Hub.DataPath);
        // a positive control: a read is counted
        await h.QueryAsync(
            "query { memoryEnabled facts(filter: { scope: { project: \"DM\" } }, first: 1) { edges { cursor } } }");
        Assert.True(reads.Count > 0, "no read transaction was counted");
        reads.Reset();

        var body = await h.QueryAsync(
            "query { facts(filter: { scope: { project: \"DM\" } }) { edges { node { displayId "
            + "project { key } cards { slug } cardCount conflict { notice } owner } } } }");

        NoErrors(body);
        var edges = Edges(body!["data"]!["facts"]!);
        Assert.Equal(100, edges.Count);
        Assert.Contains(edges, e => e!["node"]!["cards"]!.AsArray().Count > 0);
        Assert.All(edges, e => Assert.Equal("DM", e!["node"]!["project"]!["key"]!.GetValue<string>()));
        Assert.Contains(edges, e => e!["node"]!["conflict"] is not null);
        Assert.InRange(reads.Count, 1, 6);

        // with the successors and the conflicts' scoped fields: a page of 100 reads as often as a page of 30
        const string Wide =
            "query($n: Int) { facts(filter: { scope: { project: \"DM\" }, includeRetired: true }, first: $n) { edges { node { displayId "
            + "project { key } cards { slug } supersededBy { displayId } conflict { notice hubText fileText card { slug } hubFact { displayId } } } } } }";

        (int Reads, int Successors) ReadsOf(JsonNode? page, int rows)
        {
            NoErrors(page);
            var got = Edges(page!["data"]!["facts"]!);
            Assert.Equal(rows, got.Count);
            Assert.Contains(got, e => e!["node"]!["conflict"]?["card"] is not null);
            var n = reads.Count;
            reads.Reset();
            return (n, got.Count(e => e!["node"]!["supersededBy"] is not null));
        }

        reads.Reset();
        var small = ReadsOf(await h.QueryAsync(Wide, new { n = 30 }), 30);
        var large = ReadsOf(await h.QueryAsync(Wide, new { n = 100 }), 100);
        Assert.Equal((1, 9), (small.Successors, large.Successors));
        // the reads grow neither with the rows nor with resolver timing: the same exact count on both pages (WorkGoldens)
        Assert.Empty(new[]
        {
            WorkGoldens.Problem("graphql facts wide page 30 rows: reads", small.Reads),
            WorkGoldens.Problem("graphql facts wide page 100 rows: reads", large.Reads)
        }.OfType<string>());
    }

    [Fact]
    public async Task SupersededBy_HiddenNewerSuccessor_NewestSeenOneAnswered()
    {
        await using var h = await MemoryHub.StartAsync("bom.md");
        var old = (await AddAsync(h, "DM", 1, "the kettle is red"))[0];
        var seen = (await AddAsync(h, "DM", 1, "the kettle is blue"))[0];
        var hidden = (await AddAsync(h, "WK", 1, "the rollout kettle"))[0];
        await SupersedesAsync(h, old.Id, seen.Id, hidden.Id);
        Assert.True(hidden.Id > seen.Id, "the hidden successor is not the newer one");

        var body = await h.QueryAsync(
            "query($d: String!) { fact(displayId: $d, scope: { project: \"DM\" }) { supersededBy { displayId text } } "
            + "facts(filter: { scope: { project: \"DM\" }, includeRetired: true }) { edges { node { displayId supersededBy { displayId text } } } } }",
            new { d = old.DisplayId });

        NoErrors(body);
        Assert.Equal(seen.DisplayId, body!["data"]!["fact"]!["supersededBy"]!["displayId"]!.GetValue<string>());
        var onPage = Edges(body["data"]!["facts"]!).Single(e => string.Equals(
            e!["node"]!["displayId"]!.GetValue<string>(), old.DisplayId, StringComparison.Ordinal))!["node"]!;
        Assert.Equal(seen.DisplayId, onPage["supersededBy"]!["displayId"]!.GetValue<string>());
        Assert.DoesNotContain("rollout", body.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SupersededBy_OnlyHiddenSuccessor_Null()
    {
        await using var h = await MemoryHub.StartAsync("bom.md");
        var old = (await AddAsync(h, "DM", 1, "the kettle is green"))[0];
        var hidden = (await AddAsync(h, "WK", 1, "the rollout green kettle"))[0];
        await SupersedesAsync(h, old.Id, hidden.Id);

        var body = await h.QueryAsync(
            "query($d: String!) { fact(displayId: $d, scope: { project: \"DM\" }) { supersededBy { displayId } } }",
            new { d = old.DisplayId });

        NoErrors(body);
        Assert.NotNull(body!["data"]!["fact"]);
        Assert.Null(body["data"]!["fact"]!["supersededBy"]);
    }

    /// <summary>Marks <paramref name="successors" /> as superseding <paramref name="old" />, as a reword writes it.</summary>
    private static Task SupersedesAsync(MemoryHub h, long old, params long[] successors)
    {
        return h.Services.GetRequiredService<HubWriter>().WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            foreach (var f in await db.Facts.Where(f => successors.Contains(f.Id)).ToListAsync(c))
                f.SupersedesId = old;
            return await db.SaveChangesAsync(c);
        }, Ct);
    }

    /// <summary>Read transactions EF opens on this hub's database file, one per <c>HubReader</c> read.</summary>
    private sealed class ReadTransactions : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>,
        IDisposable
    {
        private readonly string _path;
        private readonly List<IDisposable> _subscriptions = [];
        private int _count;

        public ReadTransactions(string path)
        {
            _path = Path.GetFullPath(path);
            _subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));
        }

        public int Count => Volatile.Read(ref _count);

        public void Dispose()
        {
            lock (_subscriptions)
            {
                foreach (var s in _subscriptions)
                    s.Dispose();
            }
        }

        public void OnNext(DiagnosticListener value)
        {
            if (string.Equals(value.Name, DbLoggerCategory.Name, StringComparison.Ordinal))
                lock (_subscriptions)
                {
                    _subscriptions.Add(value.Subscribe(this));
                }
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (string.Equals(value.Key, RelationalEventId.TransactionUsed.Name, StringComparison.Ordinal)
                && value.Value is TransactionEventData data
                                                                    && data.Transaction.Connection?.DataSource is
                                                                    { } source &&
                                                                    string.Equals(Path.GetFullPath(source), _path,
                                                                        StringComparison.OrdinalIgnoreCase))
                Interlocked.Increment(ref _count);
        }

        public void Reset()
        {
            Interlocked.Exchange(ref _count, 0);
        }
    }
}
