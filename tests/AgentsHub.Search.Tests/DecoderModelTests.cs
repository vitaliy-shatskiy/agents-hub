using System.Text.RegularExpressions;
using AgentsHub.Search.Embeddings;
using AgentsHub.Worker.Indexer;
using Microsoft.Extensions.Configuration;

namespace AgentsHub.Search.Tests;

public sealed class DecoderModelTests : IDisposable
{
    /// <summary>
    ///     A SentencePiece-style file: spaces become <c>▁</c>, the whole text is one word, bytes stand in for an unknown
    ///     character.
    /// </summary>
    private const string Pieces = """
                                  {
                                    "added_tokens": [
                                      { "id": 0, "content": "<pad>", "single_word": false, "lstrip": false, "rstrip": false, "normalized": false, "special": true },
                                      { "id": 14, "content": "<x>", "single_word": false, "lstrip": false, "rstrip": false, "normalized": false, "special": false }
                                    ],
                                    "normalizer": { "type": "Replace", "pattern": { "String": " " }, "content": "▁" },
                                    "pre_tokenizer": { "type": "Split", "pattern": { "String": " " }, "behavior": "MergedWithPrevious", "invert": false },
                                    "post_processor": {
                                      "type": "TemplateProcessing",
                                      "single": [ { "SpecialToken": { "id": "<s>", "type_id": 0 } }, { "Sequence": { "id": "A", "type_id": 0 } }, { "SpecialToken": { "id": "</s>", "type_id": 0 } } ],
                                      "special_tokens": { "<s>": { "id": "<s>", "ids": [1], "tokens": ["<s>"] }, "</s>": { "id": "</s>", "ids": [2], "tokens": ["</s>"] } }
                                    },
                                    "model": {
                                      "type": "BPE", "dropout": null, "unk_token": "<unk>", "continuing_subword_prefix": null, "end_of_word_suffix": null,
                                      "fuse_unk": true, "byte_fallback": true, "ignore_merges": false,
                                      "vocab": { "<pad>": 0, "<s>": 1, "</s>": 2, "<unk>": 3, "a": 4, "b": 5, "c": 6, "ab": 7, "abc": 8, "▁": 9, "▁a": 10, "<0xC3>": 11, "<0xA9>": 12, "bc": 13 },
                                      "merges": [ ["a", "b"], ["ab", "c"], ["b", "c"], "▁ a" ]
                                    }
                                  }
                                  """;

    /// <summary>
    ///     A byte-level file (GPT-2 style): a regular expression cuts the words, a space is <c>Ġ</c>, a word the vocabulary
    ///     holds
    ///     whole is taken whole.
    /// </summary>
    private const string ByteLevel = """
                                     {
                                       "added_tokens": [],
                                       "normalizer": { "type": "NFC" },
                                       "pre_tokenizer": { "type": "Sequence", "pretokenizers": [
                                         { "type": "Split", "pattern": { "Regex": " ?[a-z]+|[^a-z ]" }, "behavior": "Isolated", "invert": false },
                                         { "type": "ByteLevel", "add_prefix_space": false, "trim_offsets": false, "use_regex": false } ] },
                                       "post_processor": { "type": "Sequence", "processors": [
                                         { "type": "ByteLevel", "add_prefix_space": false, "trim_offsets": false, "use_regex": false },
                                         { "type": "TemplateProcessing", "single": [ { "Sequence": { "id": "A", "type_id": 0 } }, { "SpecialToken": { "id": "<end>", "type_id": 0 } } ],
                                           "special_tokens": { "<end>": { "id": "<end>", "ids": [9], "tokens": ["<end>"] } } } ] },
                                       "model": {
                                         "type": "BPE", "dropout": null, "unk_token": null, "continuing_subword_prefix": "", "end_of_word_suffix": "",
                                         "fuse_unk": false, "byte_fallback": false, "ignore_merges": true,
                                         "vocab": { "Ġ": 0, "h": 1, "i": 2, "hi": 3, "Ġhi": 4, "!": 5, "Ġh": 6, "Ã": 7, "©": 8 },
                                         "merges": [ "h i", "Ġ h" ]
                                       }
                                     }
                                     """;

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-hf-tokenizer-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private string File(string name, string json, string? config = null)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(Path.Combine(dir, EmbeddingModelDirectory.TokenizerJsonFile), json);
        if (config is not null)
            System.IO.File.WriteAllText(Path.Combine(dir, "tokenizer_config.json"), config);
        return Path.Combine(dir, EmbeddingModelDirectory.TokenizerJsonFile);
    }

    [Fact]
    public void Bpe_LowestRankMergesFirst_BetweenTheTemplatesTokens()
    {
        var t = HfBpeTokenizer.Load(File("pieces", Pieces));

        Assert.Equal([1, 8, 2], t.Encode("abc", 64)); // a b -> ab (rank 0), ab c -> abc (rank 1), never b c (rank 2)
        Assert.Equal([1, 8, 13, 2], t.Encode("abcbc", 64));
        Assert.Equal([1, 4, 10, 2], t.Encode("a a", 64)); // the space is ▁, joined to the a after it
        Assert.Equal([1, 2], t.Encode("", 64));
    }

    [Fact]
    public void Bpe_UnknownCharacter_IsItsBytes_ElseOneUnknownToken()
    {
        var t = HfBpeTokenizer.Load(File("pieces", Pieces));

        Assert.Equal([1, 11, 12, 2], t.Encode("é", 64)); // C3 A9: both bytes are in the vocabulary
        Assert.Equal([1, 3, 4, 2], t.Encode("zza", 64)); // no byte token for z: the unknown token, a run of them fused
    }

    [Fact]
    public void Bpe_AddedToken_IsCutOutOfTheTextFirst()
    {
        var t = HfBpeTokenizer.Load(File("pieces", Pieces));

        Assert.Equal([1, 7, 14, 6, 2],
            t.Encode("ab<x>c", 64)); // without the cut, b and c on its two sides could never meet anyway; <x> is one id
        Assert.Equal([1, 14, 14, 2], t.Encode("<x><x>", 64));
    }

    [Fact]
    public void Bpe_CutOnTheRight_KeepsTheEndToken()
    {
        var t = HfBpeTokenizer.Load(File("pieces", Pieces));

        Assert.Equal([1, 4, 10, 2], t.Encode("a a a a", 4));
        Assert.Equal([1, 2], t.Encode("a a a a", 2));
        Assert.Equal([1], t.Encode("a a a a", 1));
    }

    [Fact]
    public void Bpe_ByteLevel_WordsByTheExpression_WholeWordsTakenWhole()
    {
        var t = HfBpeTokenizer.Load(File("bytes", ByteLevel));

        // "hi", " hi", "!": the second is in the vocabulary whole (ignore_merges), though its merges alone would give Ġh + i
        Assert.Equal([3, 4, 5, 9], t.Encode("hi hi!", 64));
        // é is two bytes, each its own character of the byte alphabet
        Assert.Equal([7, 8, 9], t.Encode("é", 64));
    }

    [Fact]
    public void Bpe_PaddingId_FromTheFile_ElseTheConfigBesideIt_ElseZero()
    {
        Assert.Equal(0, HfBpeTokenizer.Load(File("none", Pieces)).PaddingId);
        Assert.Equal(2, HfBpeTokenizer.Load(File("config", Pieces, """{ "pad_token": "</s>" }""")).PaddingId);
        Assert.Equal(13, HfBpeTokenizer.Load(File("own",
            Pieces.Replace("\"added_tokens\"", "\"padding\": { \"pad_id\": 13 }, \"added_tokens\"",
                StringComparison.Ordinal),
            """{ "pad_token": "</s>" }""")).PaddingId);
    }

    [Fact]
    public void Bpe_APartItDoesNotRead_IsRefusedByName_AndTheWorkerSaysUnavailable()
    {
        var wordPiece = File("wordpiece",
            Pieces.Replace("\"type\": \"BPE\"", "\"type\": \"WordPiece\"", StringComparison.Ordinal));
        var strip = File("strip",
            Pieces.Replace("\"type\": \"Replace\"", "\"type\": \"Strip\"", StringComparison.Ordinal));

        Assert.Contains("WordPiece", Assert.Throws<NotSupportedException>(() => HfBpeTokenizer.Load(wordPiece)).Message,
            StringComparison.Ordinal);
        Assert.Contains("Strip", Assert.Throws<NotSupportedException>(() => HfBpeTokenizer.Load(strip)).Message,
            StringComparison.Ordinal);
        var files = new EmbeddingModelFiles(Path.GetDirectoryName(strip)!, "model.onnx", strip,
            TokenizerKind.TokenizerJson);
        Assert.Contains("cannot be loaded",
            Assert.Throws<EmbeddingUnavailableException>(() => TextTokenizers.Load(files, true)).Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Isolated", "a|-|b|-|c")]
    [InlineData("Removed", "a|b|c")]
    [InlineData("MergedWithPrevious", "a-|b-|c")]
    [InlineData("MergedWithNext", "a|-b|-c")]
    public void Split_Behaviours(string behaviour, string expected)
    {
        Assert.Equal(expected,
            string.Join('|', HfBpeTokenizer.Split("a-b-c", new Regex("-"), behaviour, false)));
    }

    [Fact]
    public void Split_Inverted_TheMatchesAreThePieces()
    {
        Assert.Equal("ab|cd",
            string.Join('|', HfBpeTokenizer.Split("ab, cd", new Regex("[a-z]+"), "Removed", true)));
    }

    [Fact]
    public void ModelDirectory_TokenizerJson_IsTheLastChoice()
    {
        var dir = Path.Combine(_root, "model");
        Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(Path.Combine(dir, EmbeddingModelDirectory.ModelFile), "not a model");
        System.IO.File.WriteAllText(Path.Combine(dir, EmbeddingModelDirectory.TokenizerJsonFile), Pieces);

        var json = EmbeddingModelDirectory.Resolve(dir);
        Assert.Equal((TokenizerKind.TokenizerJson, EmbeddingModelDirectory.TokenizerJsonFile),
            (json.Kind, Path.GetFileName(json.Tokenizer)));
        Assert.IsType<HfBpeTokenizer>(TextTokenizers.Load(json, true));

        System.IO.File.WriteAllText(Path.Combine(dir, EmbeddingModelDirectory.VocabFile), "[PAD]\n[UNK]\n");
        Assert.Equal(TokenizerKind.WordPiece, EmbeddingModelDirectory.Resolve(dir).Kind);
    }

    [Fact]
    public void Pool_Last_IsTheLastKeptToken()
    {
        // two texts of three tokens, vectors of two values; the second text's last token is padding
        float[] hidden = [1, 0, 3, 4, 2, 2, /* text 2 */ 0, 5, 100, 100, -100, 7];
        long[] mask = [1, 1, 1, 1, 1, 0];

        Assert.Equal([2f, 2f], Pooling.Pool(PoolingKind.Last, hidden, mask, 0, 3, 2));
        Assert.Equal([100f, 100f], Pooling.Pool(PoolingKind.Last, hidden, mask, 1, 3, 2));
        Assert.Equal([0f, 0f], Pooling.Last(hidden, [0, 0, 0, 0, 0, 0], 1, 3, 2));
    }

    [Fact]
    public void WorkerOptions_LastPooling_AndALineFeedInAPrefix()
    {
        var options = WorkerOptions.From(new ConfigurationBuilder().AddCommandLine(
            ["--Embedding:Pooling=last", "--Embedding:QueryPrefix=Instruct: find the passage\nQuery:"]).Build());

        Assert.Equal((PoolingKind.Last, "Instruct: find the passage\nQuery:"), (options.Pooling, options.QueryPrefix));
        Assert.Equal(new EmbeddingRecipe(EmbeddingRecipe.LastPooling, "Instruct: find the passage\nQuery:"),
            options.Recipe);
        Assert.Equal(3, new[] { EmbeddingRecipe.MeanPooling, EmbeddingRecipe.ClsPooling, EmbeddingRecipe.LastPooling }
            .Select(p => new EmbeddingRecipe(p, "q").KeyFor("m")).Distinct().Count());
        Assert.Contains("control character", Assert.Throws<EmbeddingUnavailableException>(() =>
            WorkerOptions.From(new ConfigurationBuilder().AddCommandLine(
                ["--Embedding:QueryPrefix=a\tb"]).Build())).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyPastShape_TheBatchFirst_EveryOtherOpenSizeZero()
    {
        Assert.Equal([3L, 8, 0, 128], OnnxEmbeddingModel.EmptyPastShape([-1, 8, -1, 128], 3));
    }
}