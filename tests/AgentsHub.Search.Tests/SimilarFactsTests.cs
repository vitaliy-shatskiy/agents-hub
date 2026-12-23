using System.Numerics.Tensors;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;

namespace AgentsHub.Search.Tests;

public sealed class SimilarFactsTests
{
    private static readonly CancellationToken None = SearchTestHost.None;

    [Fact]
    public async Task CrossOrg_NeverPaired()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var a = await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        var b = await h.FactAsync(h.Personal, null,
            "monthly kettle descaled"); // the fake model ignores word order: cosine 1
        var w = await h.FactAsync(h.Work, null, "descaled monthly kettle");
        var w2 = await h.FactAsync(h.Work, null, "kettle monthly descaled");
        var model = new FakeEmbeddingModel();
        await h.EmbedAsync(model);
        foreach (var scope in new[] { OrgScope.Organisation(h.Work), OrgScope.Project(h.Acme) })
        {
            var work = Assert.Single(
                (await new SimilarFacts(h.Store, h.Memory, model.Info.Name).PairsAsync(scope, None)).Pairs);
            Assert.Equal((w.Id, w2.Id), (work.FactA, work.FactB));
        }

        var report = await new SimilarFacts(h.Store, h.Memory, model.Info.Name).PairsAsync(OrgScope.PersonalOnly, None);
        Assert.True(report.VectorsUsed);
        var pair = Assert.Single(report.Pairs);
        Assert.Equal((a.Id, b.Id), (pair.FactA, pair.FactB));
        Assert.Equal(1f, pair.Score, 4);
        Assert.DoesNotContain(report.Pairs, p => p.FactA == w.Id || p.FactB == w.Id || p.FactB == w2.Id);
    }

    [Fact]
    public async Task VectorOfAnotherLength_SkippedAndCounted()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var a = await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        var b = await h.FactAsync(h.Personal, null, "monthly kettle descaled");
        var model = new FakeEmbeddingModel();
        await h.EmbedAsync(model);
        var report =
            await new SimilarFacts(new OddLength(h.Store, h.Personal), h.Memory, model.Info.Name).PairsAsync(
                OrgScope.PersonalOnly, None);
        Assert.Equal((a.Id, b.Id), Assert.Single(report.Pairs) is var p ? (p.FactA, p.FactB) : default);
        Assert.Equal(1, report.SkippedVectors);
    }

    [Fact]
    public async Task Threshold_Respected()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var a = await h.FactAsync(h.Personal, null, "water the tomatoes every evening in july");
        var b = await h.FactAsync(h.Personal, null, "water the tomatoes every morning in july");
        await h.FactAsync(h.Personal, null, "the car insurance renews in march");
        var model = new FakeEmbeddingModel();
        await h.EmbedAsync(model);
        var cosine = TensorPrimitives.CosineSimilarity(model.Vector("water the tomatoes every evening in july").Span,
            model.Vector("water the tomatoes every morning in july").Span);
        Assert.InRange(cosine, 0.5f, 0.999f);

        var at =
            await new SimilarFacts(h.Store, h.Memory, model.Info.Name, cosine - 1e-4).PairsAsync(OrgScope.PersonalOnly,
                None);
        Assert.Equal([(a.Id, b.Id)], at.Pairs.Select(p => (p.FactA, p.FactB)));
        Assert.Empty(
            (await new SimilarFacts(h.Store, h.Memory, model.Info.Name, cosine + 1e-4).PairsAsync(OrgScope.PersonalOnly,
                None)).Pairs);
        Assert.Equal(0.92, SimilarFacts.DefaultThreshold);
        Assert.All(
            (await new SimilarFacts(h.Store, h.Memory, model.Info.Name).PairsAsync(OrgScope.PersonalOnly, None)).Pairs,
            p => Assert.True(p.Score >= 0.92));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SimilarFacts(h.Store, h.Memory, model.Info.Name, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SimilarFacts(h.Store, h.Memory, model.Info.Name, 1.01));
    }

    [Fact]
    public async Task Merge_OwnerOnly_Supersedes()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var older = await h.FactAsync(h.Personal, null, "bins go out tuesday night");
        var newer = await h.FactAsync(h.Personal, null, "tuesday night bins go out");
        var model = new FakeEmbeddingModel();
        await h.EmbedAsync(model);
        var similar = new SimilarFacts(h.Store, h.Memory, model.Info.Name);
        Assert.Single((await similar.PairsAsync(OrgScope.PersonalOnly, None)).Pairs);

        Assert.Null((await h.Memory.GetFactAsync(new FactRef(newer.Id), None)).ValidTo);
        await Assert.ThrowsAsync<RefusedException>(() => similar.MergeAsync(new FactRef(newer.Id),
            new FactRef(older.Id),
            new ChangeContext("s1", null, null, "claude", null), None));
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(newer.Id), None)).ValidTo);

        // the owner merges: the older id is kept, the newer retired into it (the other argument order: below)
        var kept = await similar.MergeAsync(new FactRef(newer.Id), new FactRef(older.Id), ChangeContext.Owner, None);
        Assert.Equal(older.Id, kept.Id);
        Assert.Null(kept.ValidTo);
        var dropped = await h.Memory.GetFactAsync(new FactRef(newer.Id), None);
        Assert.NotNull(dropped.ValidTo);
        Assert.Equal(older.Id, dropped.MergedIntoId);
        Assert.Empty((await similar.PairsAsync(OrgScope.PersonalOnly, None))
            .Pairs);
    }

    [Fact]
    public async Task NoVectors_ReportSaysSo()
    {
        await using var h = await SearchTestHost.CreateAsync();
        await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        await h.FactAsync(h.Personal, null, "monthly kettle descaled");
        var none =
            await new SimilarFacts(h.Store, h.Memory, new FakeEmbeddingModel().Info.Name).PairsAsync(
                OrgScope.PersonalOnly, None);
        Assert.Equal((false, 0), (none.VectorsUsed, none.Pairs.Count));
        var noModel = await new SimilarFacts(h.Store, h.Memory, null).PairsAsync(OrgScope.PersonalOnly, None);
        Assert.Equal((false, 0), (noModel.VectorsUsed, noModel.Pairs.Count));
    }

    [Fact]
    public async Task Merge_OlderFirst_KeepsOlder()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var older = await h.FactAsync(h.Personal, null, "recycling goes out friday");
        var newer = await h.FactAsync(h.Personal, null, "friday recycling goes out");
        var similar = new SimilarFacts(h.Store, h.Memory, "unused-model");
        Assert.Equal(older.Id,
            (await similar.MergeAsync(new FactRef(older.Id), new FactRef(newer.Id), ChangeContext.Owner, None)).Id);
        Assert.Equal(older.Id, (await h.Memory.GetFactAsync(new FactRef(newer.Id), None)).MergedIntoId);
    }

    /// <summary>A summary card repeats its DETAILS card on purpose: such a pair is never a merge candidate.</summary>
    [Theory]
    [InlineData("/mem/x/kettle.md", "/mem/x/kettle-DETAILS.md", false)]
    [InlineData("/mem/x/kettle-DETAILS.md", "/mem/x/kettle.md", false)]
    [InlineData("/mem/x/Kettle.md", "/mem/x/kettle-details.md", false)]
    [InlineData("/mem/x/kettle.md", "/mem/x/bins.md", true)]
    [InlineData("/mem/x/kettle.md", "/mem/x/kettle-details-old.md", true)]
    [InlineData("/mem/x/kettle.md", "/mem/y/kettle-DETAILS.md", true)]
    [InlineData(@"C:\mem\x\kettle.md", @"C:\mem\x\kettle-DETAILS.MD", false)]
    public async Task PairsAsync_OnACardAndItsDetailsCard_Skipped(string cardA, string cardB, bool listed)
    {
        await using var h = await SearchTestHost.CreateAsync();
        var a = await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        var b = await h.FactAsync(h.Personal, null, "monthly kettle descaled");
        await h.CardAsync(cardA, a);
        await h.CardAsync(cardB, b);
        var model = new FakeEmbeddingModel();
        await h.EmbedAsync(model);
        var pairs = (await new SimilarFacts(h.Store, h.Memory, model.Info.Name).PairsAsync(OrgScope.PersonalOnly, None))
            .Pairs;
        Assert.Equal(listed ? [(a.Id, b.Id)] : [], pairs.Select(p => (p.FactA, p.FactB)));
    }

    [Fact]
    public async Task PairsAsync_OneOfSeveralCardsTwins_Skipped()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var a = await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        var b = await h.FactAsync(h.Personal, null, "monthly kettle descaled");
        var c = await h.FactAsync(h.Personal, null, "bins go out tuesday night");
        var d = await h.FactAsync(h.Personal, null, "tuesday night bins go out");
        await h.CardAsync("/mem/x/notes.md", a, c);
        await h.CardAsync("/mem/x/kettle.md", a);
        await h.CardAsync("/mem/x/kettle-DETAILS.md", b);
        await h.CardAsync("/mem/x/bins.md", d);
        var model = new FakeEmbeddingModel();
        await h.EmbedAsync(model);
        var pairs = (await new SimilarFacts(h.Store, h.Memory, model.Info.Name).PairsAsync(OrgScope.PersonalOnly, None))
            .Pairs;
        Assert.Equal([(c.Id, d.Id)], pairs.Select(p => (p.FactA, p.FactB)));
    }

    [Fact]
    public async Task PairsAsync_SharedCardBesideTwins_Listed()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var a = await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        var b = await h.FactAsync(h.Personal, null, "monthly kettle descaled");
        await h.CardAsync("/mem/x/kettle.md", b);
        await h.CardAsync("/mem/x/kettle-DETAILS.md", a, b);
        var model = new FakeEmbeddingModel();
        await h.EmbedAsync(model);
        var pairs = (await new SimilarFacts(h.Store, h.Memory, model.Info.Name).PairsAsync(OrgScope.PersonalOnly, None))
            .Pairs;
        Assert.Equal([(a.Id, b.Id)], pairs.Select(p => (p.FactA, p.FactB)));
    }

    [Fact]
    public async Task Pairs_OrderedByScore_UnmergeablePairsLeftOut()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var a = await h.FactAsync(h.Personal, null, "water the tomatoes every evening in july");
        var b = await h.FactAsync(h.Personal, null, "july evening water the tomatoes every"); // cosine 1 with a
        var c = await h.FactAsync(h.Personal, null, "water the tomatoes every morning in july"); // below 1 with a and b
        var otherType = await h.Memory.AddFactAsync(
            new NewFact(h.Personal, null, FactType.Project, "in july every evening water the tomatoes"),
            ChangeContext.Owner, None);
        var otherProject = await h.FactAsync(h.Personal, h.Home, "every evening in july water the tomatoes");
        var model = new FakeEmbeddingModel();
        await h.EmbedAsync(model);
        var report =
            await new SimilarFacts(h.Store, h.Memory, model.Info.Name, 0.5).PairsAsync(OrgScope.PersonalOnly, None);
        Assert.Equal([(a.Id, b.Id), (a.Id, c.Id), (b.Id, c.Id)], report.Pairs.Select(p => (p.FactA, p.FactB)));
        Assert.True(report.Pairs[0].Score > report.Pairs[1].Score);
        Assert.DoesNotContain(report.Pairs,
            p => p.FactA == otherType.Id || p.FactB == otherType.Id || p.FactA == otherProject.Id ||
                 p.FactB == otherProject.Id);
    }

    private sealed class OddLength(IFactEmbeddingStore inner, long orgId) : IFactEmbeddingStore
    {
        public Task<IReadOnlyList<PendingEmbedding>> PendingAsync(string model, int limit, CancellationToken ct)
        {
            return inner.PendingAsync(model, limit, ct);
        }

        public Task SaveAsync(string model,
            IReadOnlyList<(PendingEmbedding Fact, ReadOnlyMemory<float> Vector)> vectors, ChangeContext ctx,
            CancellationToken ct)
        {
            return inner.SaveAsync(model, vectors, ctx, ct);
        }

        public Task SkipAsync(string model, IReadOnlyList<PendingEmbedding> facts, ChangeContext ctx,
            CancellationToken ct)
        {
            return inner.SkipAsync(model, facts, ctx, ct);
        }

        public async Task<IReadOnlyList<StoredVector>> AllAsync(string model, CancellationToken ct)
        {
            return [.. await inner.AllAsync(model, ct), new StoredVector(999_999, orgId, new float[] { 1, 0, 0 })];
        }

        public Task<DateTimeOffset?> NewestAsync(string model, CancellationToken ct)
        {
            return inner.NewestAsync(model, ct);
        }

        public Task<EmbeddingVersion> VersionAsync(string model, CancellationToken ct)
        {
            return inner.VersionAsync(model, ct);
        }
    }
}