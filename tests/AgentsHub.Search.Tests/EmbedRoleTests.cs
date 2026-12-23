using AgentsHub.Contracts;
using AgentsHub.Search.Embeddings;
using AgentsHub.Worker.Indexer;
using Grpc.Core;
using Microsoft.Extensions.Configuration;

namespace AgentsHub.Search.Tests;

public sealed class EmbedRoleTests
{
    private static readonly EmbeddingRecipe E5 = new(QueryPrefix: "query: ", PassagePrefix: "passage: ");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Recipe_PrefixByRole()
    {
        Assert.Equal("query: kettle", E5.Apply(EmbedRole.Query, "kettle"));
        Assert.Equal("passage: kettle", E5.Apply(EmbedRole.Passage, "kettle"));
        Assert.Equal("kettle", EmbeddingRecipe.Default.Apply(EmbedRole.Query, "kettle"));
        var instruction = new EmbeddingRecipe(EmbeddingRecipe.ClsPooling,
            "Represent this sentence for searching relevant passages: ");
        Assert.Equal("kettle", instruction.Apply(EmbedRole.Passage, "kettle"));
        Assert.StartsWith("Represent", instruction.Apply(EmbedRole.Query, "kettle"), StringComparison.Ordinal);
    }

    [Fact]
    public void Recipe_DefaultKeyIsTheName_EveryChangeIsAnotherKey()
    {
        Assert.Equal("e5", EmbeddingRecipe.Default.KeyFor("e5"));
        Assert.Equal("e5", new EmbeddingRecipe().KeyFor("e5"));
        EmbeddingRecipe[] recipes =
        [
            new(EmbeddingRecipe.ClsPooling), new(QueryPrefix: "query: "), new(PassagePrefix: "passage: "),
            new(QueryPrefix: "query:"), E5,
            new(QueryPrefix: "passage: ", PassagePrefix: "query: "), E5 with { Pooling = EmbeddingRecipe.ClsPooling }
        ];

        var keys = recipes.Select(r => r.KeyFor("e5")).ToList();

        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.All(keys, k => Assert.Matches("^e5#[0-9a-f]{8}$", k));
        Assert.Equal(E5.KeyFor("e5"),
            new EmbeddingRecipe(QueryPrefix: "query: ", PassagePrefix: "passage: ").KeyFor("e5"));
        Assert.StartsWith("e5-base#", E5.KeyFor("e5-base"), StringComparison.Ordinal);
    }

    [Fact]
    public void Tokenize_TheRolesPrefixFirst_CutWithThePrefixCounted()
    {
        var tokenizer = new CharTokenizer();
        var recipe = new EmbeddingRecipe(QueryPrefix: "q: ", PassagePrefix: "p: ");

        var query = OnnxEmbeddingModel.Tokenize(tokenizer, recipe, ["ab", "c"], EmbedRole.Query, 8, Ct);
        var passage = OnnxEmbeddingModel.Tokenize(tokenizer, recipe, ["abcdefgh"], EmbedRole.Passage, 8, Ct);

        Assert.Equal([("q: ab", 8), ("q: c", 8), ("p: abcdefgh", 8)], tokenizer.Seen);
        Assert.Equal([1, 'q', ':', ' ', 'a', 'b', 2], query[0]);
        // the prefix's three tokens take room from the text: 8 = start, "p: ", "abc", end
        Assert.Equal([1, 'p', ':', ' ', 'a', 'b', 'c', 2], passage[0]);
    }

    [Fact]
    public void Pool_ClsIsTheFirstToken_MeanTheKeptTokens()
    {
        // two texts of three tokens, vectors of two values; the second text's last token is padding
        float[] hidden = [1, 0, 3, 4, 2, 2, /* text 2 */ 0, 5, 100, 100, -100, 7];
        long[] mask = [1, 1, 1, 1, 1, 0];

        Assert.Equal([1f, 0f], Pooling.Pool(PoolingKind.Cls, hidden, mask, 0, 3, 2));
        Assert.Equal([0f, 5f], Pooling.Pool(PoolingKind.Cls, hidden, mask, 1, 3, 2));
        Assert.Equal([2f, 2f], Pooling.Pool(PoolingKind.Mean, hidden, mask, 0, 3, 2));
        Assert.Equal([50f, 52.5f], Pooling.Pool(PoolingKind.Mean, hidden, mask, 1, 3, 2));
    }

    [Fact]
    public void WorkerOptions_Prefixes_SpacesKept_FormTheRecipe()
    {
        var options = WorkerOptions.From(new ConfigurationBuilder().AddCommandLine(
        [
            "--Embedding:ModelName=e5", "--Embedding:QueryPrefix=query: ", "--Embedding:PassagePrefix=passage: ",
            "--Embedding:Pooling=cls", "--Embedding:MaxInputTokens=8192"
        ]).Build());

        Assert.Equal(("query: ", "passage: ", 8192),
            (options.QueryPrefix, options.PassagePrefix, options.MaxInputTokens));
        Assert.Equal(E5 with { Pooling = EmbeddingRecipe.ClsPooling }, options.Recipe);
        Assert.Equal(EmbeddingRecipe.Default, new WorkerOptions("p", null).Recipe);
        Assert.Equal(EmbeddingRecipe.Default,
            WorkerOptions.From(new ConfigurationBuilder()
                .AddCommandLine(["--Embedding:QueryPrefix=", "--Embedding:PassagePrefix="]).Build()).Recipe);
    }

    [Fact]
    public void WorkerOptions_PrefixTooLongOrWithAControlCharacter_Unavailable()
    {
        // a line feed is the one control character a prefix may hold (some models' instructions have one)
        foreach (var (key, value) in new[]
                 {
                     ("QueryPrefix", "query:\r"), ("PassagePrefix", "passage:\0"),
                     ("QueryPrefix", new string('q', WorkerOptions.MaxPrefix + 1))
                 })
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [$"Embedding:{key}"] = value }).Build();
            Assert.Contains($"Embedding:{key}",
                Assert.Throws<EmbeddingUnavailableException>(() => WorkerOptions.From(config)).Message);
        }

        var longest = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Embedding:QueryPrefix"] = new('q', WorkerOptions.MaxPrefix) }).Build();
        Assert.Equal(WorkerOptions.MaxPrefix, WorkerOptions.From(longest).QueryPrefix.Length);
    }

    [Fact]
    public async Task Service_UnknownRoles_HoldNoPlace_AValidCallStillRuns()
    {
        var model = new FakeEmbeddingModel();
        var options = new WorkerOptions("p", null);
        using var service = new EmbedderService(model, options);

        // more refused calls than the model has places for: none of them may stay counted
        for (var i = 0; i < options.MaxWaitingCalls + 2; i++)
            Assert.Equal(StatusCode.InvalidArgument,
                (await Assert.ThrowsAsync<RpcException>(() =>
                    service.EmbedAsync(new EmbedRequest { Texts = { "x" }, Role = (EmbedTextRole)7 }, Ct))).StatusCode);
        var reply = await service.EmbedAsync(new EmbedRequest { Texts = { "kettle" }, Role = EmbedTextRole.Query }, Ct);

        Assert.Single(reply.Vectors);
        Assert.Equal([EmbedRole.Query], model.Roles);
    }

    [Fact]
    public void PrefixRoom_APrefixMustLeaveSixteenTokensForTheText()
    {
        var tokenizer = new CharTokenizer();
        // "q: " is 3 tokens and the start and end 2: 21 leaves 16, 20 leaves 15
        OnnxEmbeddingModel.CheckPrefixRoom(tokenizer, new WorkerOptions("p", null, QueryPrefix: "q: "), 21);
        OnnxEmbeddingModel.CheckPrefixRoom(tokenizer, new WorkerOptions("p", null),
            8);

        var query = Assert.Throws<EmbeddingUnavailableException>(() =>
            OnnxEmbeddingModel.CheckPrefixRoom(tokenizer, new WorkerOptions("p", null, QueryPrefix: "q: "), 20));
        var passage = Assert.Throws<EmbeddingUnavailableException>(() =>
            OnnxEmbeddingModel.CheckPrefixRoom(tokenizer,
                new WorkerOptions("p", null, PassagePrefix: new string('p', 200)), 64));

        Assert.Equal(
            "Embedding:QueryPrefix leaves 15 of the 20 input tokens (Embedding:MaxInputTokens) for the text; at least 16 must remain",
            query.Message);
        Assert.StartsWith("Embedding:PassagePrefix leaves 0 of the 64", passage.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Service_RoleReachesTheModel_NoRoleIsPassage_UnknownRefused()
    {
        var model = new FakeEmbeddingModel();
        using var service = new EmbedderService(model, new WorkerOptions("p", null));
        // what a core without the role field sends: field 1 (texts) = "a", nothing else
        var old = EmbedRequest.Parser.ParseFrom([0x0A, 0x01, (byte)'a']);

        await service.EmbedAsync(old, Ct);
        await service.EmbedAsync(new EmbedRequest { Texts = { "b" }, Role = EmbedTextRole.Query }, Ct);
        await service.EmbedAsync(new EmbedRequest { Texts = { "c" }, Role = EmbedTextRole.Passage }, Ct);
        var unknown = await Assert.ThrowsAsync<RpcException>(() =>
            service.EmbedAsync(new EmbedRequest { Texts = { "d" }, Role = (EmbedTextRole)7 }, Ct));

        Assert.Equal(["a"], old.Texts);
        Assert.Equal(EmbedTextRole.Passage, old.Role);
        Assert.Equal([EmbedRole.Passage, EmbedRole.Query, EmbedRole.Passage], model.Roles);
        Assert.Equal(StatusCode.InvalidArgument, unknown.StatusCode);
        Assert.Equal(["a", "b", "c"], model.Embedded);
    }

    /// <summary>
    ///     One id per character between a start (1) and an end (2) id, the row cut to the asked count as the real
    ///     tokenizers do.
    /// </summary>
    private sealed class CharTokenizer : ITextTokenizer
    {
        public List<(string Text, int Max)> Seen { get; } = [];
        public long PaddingId => 0;

        public long[] Encode(string text, int maxTokens)
        {
            Seen.Add((text, maxTokens));
            return [1, .. text.Take(maxTokens - 2).Select(c => (long)c), 2];
        }
    }
}