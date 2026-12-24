using System.Net;
using AgentsHub.Memory;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Search;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactMutationKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A card file the hub reads again or cannot reproduce, and the guard of fact mutations.</summary>
public sealed class GraphqlFactMutationCardFileTests(SharedMemoryHub shared) : IClassFixture<SharedMemoryHub>
{
    [Fact]
    public async Task ReadCardFile_AfterTheHookRead_StillRunsAPass()
    {
        RecordingBackFlow? flow = null;
        await using var h = await MemoryHub.StartAsync(KettleCard(new MemoryHubOptions
        {
            Configure = b =>
            {
                var original = b.Services.Last(d => d.ServiceType == typeof(IBackFlow));
                b.Services.Remove(original);
                b.Services.AddSingleton<IBackFlow>(s =>
                    flow = new RecordingBackFlow((IBackFlow)original.ImplementationFactory!(s)));
            }
        }));
        var card = await CardIdAsync(h, "kettle");
        await File.WriteAllTextAsync(KettlePath(h),
            Kettle.Replace("in the kitchen", "in the pantry", StringComparison.Ordinal), Ct);
        // the hook's ping read the edit already
        Assert.True((await h.Services.GetRequiredService<IBackFlow>().FileChangedAsync(KettlePath(h), Agent, Ct))
            .Updated > 0);
        lock (flow!.Forced)
        {
            flow.Forced.Clear();
        }

        var body = await h.QueryAsync(ReadCard, new { c = card });

        NoErrors(body);
        Assert.Equal([true], flow.Forced);
        Assert.False(body!["data"]!["readCardFile"]!["changed"]!.GetValue<bool>());
        Assert.True(body["data"]!["readCardFile"]!["file"]!["equal"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ReadCardFile_Unreproducible_ChangesNothing_SaysWhy()
    {
        await using var h = await MemoryHub.StartAsync("mixed-endings.md");
        var card = await CardIdAsync(h, "mixed-endings");
        var rows = LogRows(h);

        var body = await h.QueryAsync(ReadCard, new { c = card });

        NoErrors(body);
        var read = body!["data"]!["readCardFile"]!;
        Assert.False(read["changed"]!.GetValue<bool>());
        Assert.False(read["file"]!["equal"]!.GetValue<bool>());
        Assert.False(string.IsNullOrEmpty(read["file"]!["firstDifference"]!["reason"]!.GetValue<string>()));
        Assert.Equal(rows, LogRows(h));
    }

    [Fact]
    public async Task KeepSimilarPair_LeavesTheReview()
    {
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Args = ["--Search:Enabled=true"],
            Configure = b => b.Services.AddSingleton(s => new SimilarFacts(s.GetRequiredService<IFactEmbeddingStore>(),
                s.GetRequiredService<IMemoryService>(), "test-model"))
        });
        var a = await AddAsync(h, "DM", "The kettle is old.");
        var b = await AddAsync(h, "DM", "The kettle is quite old.");
        var store = h.Services.GetRequiredService<IFactEmbeddingStore>();
        var pending = (await store.PendingAsync("test-model", 50, Ct)).ToDictionary(p => p.FactId);
        await store.SaveAsync("test-model",
            [(pending[a.Id], new float[] { 1, 0 }), (pending[b.Id], new float[] { 1, 0 })], ChangeContext.Owner, Ct);
        const string Review = "query { importReview(scope: { project: \"DM\" }) { similarCount } }";
        Assert.Equal(1, (await h.QueryAsync(Review))!["data"]!["importReview"]!["similarCount"]!.GetValue<int>());

        var body = await h.QueryAsync("mutation($a: ID!, $b: ID!) { keepSimilarPair(a: $a, b: $b) }",
            new { a = (await NodeAsync(h, a.DisplayId, Cs)).Id, b = (await NodeAsync(h, b.DisplayId, Cs)).Id });

        NoErrors(body);
        Assert.True(body!["data"]!["keepSimilarPair"]!.GetValue<bool>());
        Assert.Equal(0, (await h.QueryAsync(Review))!["data"]!["importReview"]!["similarCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task Mutation_WithoutHeader_403_OverFactMutation()
    {
        var h = shared.Hub;
        var cs = await shared.ProjectAsync();
        var fact = await AddAsync(h, cs.Key, "The kettle is old.");
        var (id, revision) = await NodeAsync(h, fact.DisplayId, cs.Scope);
        var rows = LogRows(h);

        var (status, _) = await h.Site.SendAsync(Update,
            new { id, r = revision, p = new { kind = "rule" }, s = cs.Scope }, false);

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(rows, LogRows(h));
        Assert.Null((await FactAsync(h, fact.Id)).Kind);
    }
}
