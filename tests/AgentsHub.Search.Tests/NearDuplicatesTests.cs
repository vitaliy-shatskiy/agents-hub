using System.Numerics.Tensors;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Search.Embeddings;

namespace AgentsHub.Search.Tests;

public sealed class NearDuplicatesTests
{
    private static readonly CancellationToken None = SearchTestHost.None;

    /// <summary>No time cap: <see cref="NearDuplicates.DefaultCap" /> is 3 s of wall clock, which a loaded test run can exceed. The cap's own test sets its own.</summary>
    private static readonly TimeSpan NoCap = Timeout.InfiniteTimeSpan;

    private static NewFact New(long org, string text)
    {
        return new NewFact(org, null, FactType.Feedback, text);
    }

    [Fact]
    public void Tokens_IdentifiersStayWhole_WordsFolded()
    {
        var tokens = NearDuplicates.Tokens("See F-123, DM-45 and `C:\\work\\x.ps1` (v1.2.3, 6a1239a). The END.");

        Assert.Equal(
            new[] { "see", "f-123", "dm-45", "and", "c:\\work\\x.ps1", "v1.2.3", "6a1239a", "the", "end" }.Order(
                StringComparer.Ordinal),
            tokens.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Decide_NearCopyWithAnotherRareToken_Vetoed_RewordingIsDuplicate()
    {
        var tokens = NearDuplicates.Tokens("The deploy reads the Grafana board first.");
        NearCandidate[] product = [new(1, "The deploy reads the Kibana board first.", 0.97f)];
        NearCandidate[] wording = [new(2, "The deploy reads the Grafana board before anything.", 0.95f)];

        Assert.Null(NearDuplicates.Decide(tokens, product, 0.9, _ => 1));
        Assert.Equal(new NearDuplicate(2, 0.95f),
            NearDuplicates.Decide(tokens, wording, 0.9, _ => NearDuplicates.RareDocuments + 1));
        Assert.Null(NearDuplicates.Decide(tokens, wording, 0.96, _ => NearDuplicates.RareDocuments + 1));
    }

    [Fact]
    public async Task AddTarget_SameWordsLive_Twin_RetiredOrOtherOrg_None()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var live = await h.FactAsync(h.Personal, null, "The kettle is descaled monthly.");
        var retired = await h.FactAsync(h.Personal, null, "The kettle is red.");
        await h.Memory.RetireFactAsync(new FactRef(retired.Id), null, ChangeContext.Owner, None);
        await h.FactAsync(h.Work, null, "The office kettle is blue.");

        Assert.Equal(new FactTarget(h.Personal, live.Id),
            await h.Memory.AddTargetAsync(New(h.Personal, "the kettle is  DESCALED monthly"), None));
        Assert.Equal(new FactTarget(h.Personal, null),
            await h.Memory.AddTargetAsync(New(h.Personal, "The kettle is red."), None));
        Assert.Equal(new FactTarget(h.Personal, null),
            await h.Memory.AddTargetAsync(New(h.Personal, "The office kettle is blue."), None));
        Assert.Equal(h.Work,
            (await h.Memory.AddTargetAsync(new NewFact(h.Personal, h.Acme, FactType.Feedback, "x"), None)).OrgId);
    }

    [Fact]
    public async Task Find_Rewording_Duplicate()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var kept = await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        var model = new FakeEmbeddingModel();
        await h.EmbedAsync(model);

        var check = await new NearDuplicates(h.Memory, model, new ExactIndex(h.Store, model.Info.Name), cap: NoCap)
            .FindAsync(h.Personal,
                New(h.Personal, "monthly kettle descaled"), None); // the fake model ignores word order: cosine 1

        Assert.Equal(kept.Id, check.Duplicate?.FactId);
        Assert.Null(check.NotRun);
    }

    [Fact]
    public async Task Find_NearCopyWithAnotherId_NotDuplicate()
    {
        await using var h = await SearchTestHost.CreateAsync();
        await h.FactAsync(h.Personal, null, "the nightly deploy reads ticket F-101 first");
        var model = new FakeEmbeddingModel();
        await h.EmbedAsync(model);
        const string text = "the nightly deploy reads ticket F-202 first";
        var cosine = TensorPrimitives.Dot(model.Vector("the nightly deploy reads ticket F-101 first").Span,
            model.Vector(text).Span);

        var check = await new NearDuplicates(h.Memory, model, new ExactIndex(h.Store, model.Info.Name), cosine - 1e-4,
            NoCap).FindAsync(h.Personal,
            New(h.Personal, text), None);

        Assert.InRange(cosine, 0.5f, 0.99f);
        Assert.Equal(NearCheck.None, check);
    }

    [Fact]
    public async Task Find_RetiredOrOtherOrgHit_NotDuplicate()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var retired = await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        await h.Memory.RetireFactAsync(new FactRef(retired.Id), null, ChangeContext.Owner, None);
        var work = await h.FactAsync(h.Work, null, "kettle descaled monthly");
        var otherType = await h.Memory.AddFactAsync(
            new NewFact(h.Personal, null, FactType.User, "kettle descaled monthly"), ChangeContext.Owner, None);
        // an index built before the retire, and one that answers for every organisation: the facts themselves decide
        var index = new FixedIndex(new VectorHit(retired.Id, 1), new VectorHit(work.Id, 1),
            new VectorHit(otherType.Id, 1));

        var check = await new NearDuplicates(h.Memory, new FakeEmbeddingModel(), index, cap: NoCap).FindAsync(
            h.Personal, New(h.Personal, "monthly kettle descaled"), None);

        Assert.Equal(NearCheck.None, check);
    }

    [Fact]
    public async Task Find_ModelDown_NotRun()
    {
        await using var h = await SearchTestHost.CreateAsync();
        await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        var fake = new FakeEmbeddingModel();
        await h.EmbedAsync(fake);

        var check = await new NearDuplicates(h.Memory, new TopicModel("kettle") { Down = true },
                new ExactIndex(h.Store, fake.Info.Name))
            .FindAsync(h.Personal, New(h.Personal, "monthly kettle descaled"), None);

        Assert.Equal(new NearCheck(null, "the worker is down"), check);
    }

    [Fact]
    public async Task Find_SlowerThanTheCap_NotRun()
    {
        await using var h = await SearchTestHost.CreateAsync();
        await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        var fake = new FakeEmbeddingModel();
        await h.EmbedAsync(fake);

        var check = await new NearDuplicates(h.Memory, new SilentModel(), new ExactIndex(h.Store, fake.Info.Name),
                cap: TimeSpan.FromMilliseconds(100))
            .FindAsync(h.Personal, New(h.Personal, "monthly kettle descaled"), None);

        Assert.Null(check.Duplicate);
        Assert.Equal("it took longer than 0.1 s", check.NotRun);
    }

    [Fact]
    public async Task Find_NoModel_NotRun()
    {
        await using var h = await SearchTestHost.CreateAsync();

        var check = await new NearDuplicates(h.Memory, null, null).FindAsync(h.Personal, New(h.Personal, "x"), None);

        Assert.StartsWith("no embedding model is configured", check.NotRun, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(IndexFailures))]
    public async Task Find_IndexFails_NotRun_AddGoesThrough(Exception failure)
    {
        await using var h = await SearchTestHost.CreateAsync();
        await h.FactAsync(h.Personal, null, "kettle descaled monthly");

        var check = await new NearDuplicates(h.Memory, new FakeEmbeddingModel(), new ThrowingIndex(failure), cap: NoCap)
            .FindAsync(h.Personal, New(h.Personal, "monthly kettle descaled"), None);

        Assert.Null(check.Duplicate);
        Assert.Equal("the vector index failed: " + failure.Message, check.NotRun);
    }

    public static TheoryData<Exception> IndexFailures()
    {
        return
        [
            DimensionMismatch("dimension"), new IOException("build failed"),
            new InvalidDataException("retry failed"), new UnauthorizedAccessException("denied")
        ];
    }

    private static ArgumentException DimensionMismatch(string parameterName)
    {
        return new ArgumentException("dimension mismatch", parameterName);
    }

    [Fact]
    public async Task Find_CallerCancels_Propagates_NotReportedAsSlow()
    {
        await using var h = await SearchTestHost.CreateAsync();
        await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        var fake = new FakeEmbeddingModel();
        await h.EmbedAsync(fake);
        var model = new SilentModel();
        using var cts = new CancellationTokenSource();

        var find = new NearDuplicates(h.Memory, model, new ExactIndex(h.Store, fake.Info.Name),
                cap: TimeSpan.FromMinutes(5))
            .FindAsync(h.Personal, New(h.Personal, "monthly kettle descaled"), cts.Token);
        await model.Entered.Task.WaitAsync(TestTimeouts.Hang, None);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => find.WaitAsync(TestTimeouts.Hang, None));
    }

    [Fact]
    public async Task Find_HitInAnotherProject_NotDuplicate_SameProject_Duplicate()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var garden = await h.FactAsync(h.Personal, h.Garden, "kettle descaled monthly");
        var index = new FixedIndex(new VectorHit(garden.Id, 1));
        var near = new NearDuplicates(h.Memory, new FakeEmbeddingModel(), index, cap: NoCap);

        var home = await near.FindAsync(h.Personal,
            new NewFact(h.Personal, h.Home, FactType.Feedback, "monthly kettle descaled"), None);
        var wide = await near.FindAsync(h.Personal, New(h.Personal, "monthly kettle descaled"), None);
        var same = await near.FindAsync(h.Personal,
            new NewFact(h.Personal, h.Garden, FactType.Feedback, "monthly kettle descaled"), None);

        Assert.Equal(NearCheck.None, home);
        Assert.Equal(NearCheck.None, wide);
        Assert.Equal(garden.Id, same.Duplicate?.FactId);
    }

    [Fact]
    public async Task Find_OrgWideHit_DuplicateOfAProjectFact()
    {
        await using var h = await SearchTestHost.CreateAsync();
        var wide = await h.FactAsync(h.Personal, null, "kettle descaled monthly");
        var near = new NearDuplicates(h.Memory, new FakeEmbeddingModel(), new FixedIndex(new VectorHit(wide.Id, 1)),
            cap: NoCap);

        var check = await near.FindAsync(h.Personal,
            new NewFact(h.Personal, h.Home, FactType.Feedback, "monthly kettle descaled"), None);

        Assert.Equal(wide.Id, check.Duplicate?.FactId);
    }

    [Fact]
    public void Decide_DifferenceOfMoreThanMaxEditTokens_IsRewording_EvenWithRareTokens()
    {
        var tokens = NearDuplicates.Tokens("alpha beta");
        NearCandidate[] atTheLimit = [new(1, "alpha beta " + Words(NearDuplicates.MaxEditTokens), 0.95f)];
        NearCandidate[] pastIt = [new(2, "alpha beta " + Words(NearDuplicates.MaxEditTokens + 1), 0.95f)];

        Assert.Null(NearDuplicates.Decide(tokens, atTheLimit, 0.9, _ => 1));
        Assert.Equal(new NearDuplicate(2, 0.95f), NearDuplicates.Decide(tokens, pastIt, 0.9, _ => 1));
    }

    [Fact]
    public void Decide_RareBoundary_TwentyDocumentsIsRare_TwentyOneIsNot()
    {
        var tokens = NearDuplicates.Tokens("the deploy reads path one");
        NearCandidate[] other = [new(1, "the deploy reads path two", 0.95f)];

        Assert.Null(NearDuplicates.Decide(tokens, other, 0.9, _ => NearDuplicates.RareDocuments));
        Assert.Equal(new NearDuplicate(1, 0.95f),
            NearDuplicates.Decide(tokens, other, 0.9, _ => NearDuplicates.RareDocuments + 1));
    }

    [Fact]
    public void Tokens_DigitsAndOptionsKept_SingleLettersDropped()
    {
        var tokens = NearDuplicates.Tokens("Step 3 of a deploy: run git branch -D x, not -d; or --Force. Then 2026.");

        Assert.Equal(
            new[]
            {
                "step", "3", "of", "deploy", "run", "git", "branch", "-D", "not", "-d", "or", "--Force", "then", "2026"
            }.Order(StringComparer.Ordinal),
            tokens.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Step 3 of the deploy runs migrations.", "Step 5 of the deploy runs migrations.")]
    [InlineData("Delete a branch with git branch -D name.", "Delete a branch with git branch -d name.")]
    public void Decide_OnlyNumbersOrOptionsDiffer_Vetoed_WhateverTheirFrequency(string text, string other)
    {
        NearCandidate[] candidates = [new(1, other, 0.99f)];

        Assert.Null(NearDuplicates.Decide(NearDuplicates.Tokens(text), candidates, 0.9, _ => 1000));
    }

    [Theory]
    [InlineData("The alpha deploy was verified on 14.10.2026.", "The alpha deploy was verified on 15.10.2026.")]
    [InlineData("The alpha deploy was verified on 2026-10-14.", "The alpha deploy was verified on 2026-10-15.")]
    [InlineData("The alpha deploy was verified on 14.10.", "The alpha deploy was verified on 15.10 (2026-10).")]
    [InlineData("The deploy reads C:\\work\\a.json first.", "The deploy reads D:\\work\\deploy\\b.json first.")]
    [InlineData("The launcher lives in ~/bin/launcher.ps1.",
        "The launcher lives in ~/tools/launcher/launcher.ps1.")]
    [InlineData("Docs at https://example.com/deploy describe it.",
        "Docs at http://docs.example.org/v2/deploy describe it.")]
    [InlineData("See [the card](docs/deploy-card.md) for it.", "See [the card](../ops/deploy-card.md) for it.")]
    public void Decide_OnlyDatesPathsOrLinksDiffer_IsDuplicate_EvenWhenRare(string text, string other)
    {
        NearCandidate[] candidates = [new(1, other, 0.99f)];

        Assert.Equal(new NearDuplicate(1, 0.99f),
            NearDuplicates.Decide(NearDuplicates.Tokens(text), candidates, 0.9, _ => 1));
    }

    [Theory]
    [InlineData("Run build.ps1 before the deploy.", "Run deploy.ps1 before the deploy.")]
    [InlineData("See [the card](deploy-card.md) for it.", "See [the card](ops/deploy-card.md) for it.")]
    [InlineData("Alerts of 14.10.2026 go to the Grafana board.", "Alerts of 15.10.2026 go to the Kibana board.")]
    [InlineData("Release 1.2 ships the Grafana board.", "Release 1.3 ships the Grafana board.")]
    public void Decide_RareBareFileNameWordOrVersionDiffers_Vetoed(string text, string other)
    {
        NearCandidate[] candidates = [new(1, other, 0.99f)];

        Assert.Null(NearDuplicates.Decide(NearDuplicates.Tokens(text), candidates, 0.9, _ => 1));
    }

    [Fact]
    public void Decide_PathsCountAsEdits_PastMaxEditTokensIsRewording_EvenWithARareWord()
    {
        var tokens = NearDuplicates.Tokens("alpha beta Grafana");
        var paths = string.Join(' ',
            Enumerable.Range(1, NearDuplicates.MaxEditTokens).Select(i => $"C:\\work\\f{i}.ps1"));
        NearCandidate[] candidates = [new(1, "alpha beta Kibana " + paths, 0.95f)];

        Assert.Equal(new NearDuplicate(1, 0.95f), NearDuplicates.Decide(tokens, candidates, 0.9, _ => 1));
    }


    [Fact]
    public void Decide_SameTokens_IsDuplicate()
    {
        NearCandidate[] candidates = [new(1, "Step 3 of the deploy runs migrations.", 0.99f)];

        Assert.Equal(new NearDuplicate(1, 0.99f),
            NearDuplicates.Decide(NearDuplicates.Tokens("the deploy runs migrations at step 3"), candidates, 0.9,
                _ => 1000));
    }

    private static string Words(int n)
    {
        return string.Join(' ', Enumerable.Range(1, n).Select(i => $"word{i:00}"));
    }

    private sealed class ThrowingIndex(Exception failure) : IVectorIndex
    {
        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct)
        {
            return SearchAsync(query, k, null, ct);
        }

        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k,
            IReadOnlyCollection<long>? orgIds, CancellationToken ct)
        {
            throw failure;
        }

        public Task<int> CountAsync(CancellationToken ct)
        {
            return Task.FromResult(1);
        }

        public void Invalidate()
        {
        }
    }

    private sealed class FixedIndex(params VectorHit[] hits) : IVectorIndex
    {
        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct)
        {
            return SearchAsync(query, k, null, ct);
        }

        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k,
            IReadOnlyCollection<long>? orgIds, CancellationToken ct)
        {
            return Task.FromResult<IReadOnlyList<VectorHit>>(hits);
        }

        public Task<int> CountAsync(CancellationToken ct)
        {
            return Task.FromResult(hits.Length);
        }

        public void Invalidate()
        {
        }
    }

    private sealed class SilentModel : IEmbeddingModel
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public EmbeddingModelInfo Info { get; } = new("silent-1", 32, 512);

        public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
            CancellationToken ct)
        {
            Entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return [];
        }
    }
}