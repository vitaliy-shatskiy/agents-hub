using System.Numerics.Tensors;
using System.Text;
using AgentsHub.Contracts;
using AgentsHub.Search.Embeddings;
using AgentsHub.Worker.Indexer;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.Configuration;

namespace AgentsHub.Search.Tests;

public sealed class WorkerModelTests : IDisposable
{
    /// <summary>A local model directory for the one test that runs a real model; unset: that test is skipped.</summary>
    public const string ModelDirVariable = "AGENTSHUB_TEST_MODEL_DIR";

    private const string Vocab = "[PAD]\n[UNK]\n[CLS]\n[SEP]\n[MASK]\nthe\nkettle\nis\ndescaled\n";
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-model-").FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    /// <summary>A directory shaped as a model directory; its model file is not a model.</summary>
    private string ModelDir(string name, bool model = true, params string[] tokenizers)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        if (model)
            File.WriteAllText(Path.Combine(dir, EmbeddingModelDirectory.ModelFile), "not an onnx model");
        foreach (var t in tokenizers)
            File.WriteAllText(Path.Combine(dir, t),
                string.Equals(t, EmbeddingModelDirectory.VocabFile, StringComparison.Ordinal) ? Vocab : "not a sentencepiece model");
        return dir;
    }

    private static EmbedRequest Request(params string[] texts)
    {
        var r = new EmbedRequest();
        r.Texts.AddRange(texts);
        return r;
    }

    [Fact]
    public void Worker_ModelPathMustBeLocalFile()
    {
        var good = ModelDir("good", true, EmbeddingModelDirectory.VocabFile);
        (string? Dir, string Why)[] refused =
        [
            (null, "no model directory is configured"),
            ("  ", "no model directory is configured"),
            ("https://models.example/multilingual-e5-small", "is an address"),
            ("file://server/models/e5", "is an address"),
            (@"\\fileserver\models\e5", "is a network share"),
            (@"\\?\UNC\fileserver\models\e5", "is a network share"),
            ("//fileserver/models/e5", "is a network share"),
            (Path.Combine("models", "e5"), "is not a full path"),
            (Path.Combine(_root, "absent"), "does not exist"),
            (ModelDir("no-model", false, EmbeddingModelDirectory.VocabFile), "holds no model.onnx"),
            (ModelDir("no-tokenizer"), "holds no tokenizer file")
        ];

        foreach (var (dir, why) in refused)
        {
            Assert.Contains(why,
                Assert.Throws<EmbeddingUnavailableException>(() => EmbeddingModelDirectory.Resolve(dir)).Message);
            Assert.Contains(why,
                Assert.Throws<EmbeddingUnavailableException>(() => OnnxEmbeddingModel.Load(new WorkerOptions("p", dir)))
                    .Message);
        }

        Assert.Equal(Path.Combine(good, "model.onnx"),
            EmbeddingModelDirectory.Resolve(good + Path.DirectorySeparatorChar).Model);
    }

    [Fact]
    public void ModelDirectory_TokenizerKindFromItsFile()
    {
        Assert.Equal(TokenizerKind.WordPiece,
            EmbeddingModelDirectory.Resolve(ModelDir("wp", true, EmbeddingModelDirectory.VocabFile)).Kind);
        var sp = EmbeddingModelDirectory.Resolve(ModelDir("sp", true, EmbeddingModelDirectory.SentencePieceFile));
        Assert.Equal((TokenizerKind.SentencePiece, EmbeddingModelDirectory.SentencePieceFile),
            (sp.Kind, Path.GetFileName(sp.Tokenizer)));
        Assert.Equal(TokenizerKind.WordPiece,
            EmbeddingModelDirectory.Resolve(ModelDir("both", true, EmbeddingModelDirectory.VocabFile,
                EmbeddingModelDirectory.SentencePieceFile)).Kind);
    }

    [Theory]
    [InlineData("Threads", "0")]
    [InlineData("Threads", "two")]
    [InlineData("BatchSize", "-1")]
    [InlineData("MaxBatchChars", "12")]
    [InlineData("Pooling", "max")]
    [InlineData("Lowercase", "yes")]
    [InlineData("WatchParent", "1")]
    public void WorkerOptions_BadValue_Unavailable(string key, string value)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { [$"Embedding:{key}"] = value }).Build();

        Assert.Contains($"Embedding:{key}",
            Assert.Throws<EmbeddingUnavailableException>(() => WorkerOptions.From(config)).Message);
    }

    [Fact]
    public void WorkerOptions_FromTheCommandLine_DefaultsForTheRest()
    {
        var options = WorkerOptions.From(new ConfigurationBuilder().AddCommandLine(
        [
            "--Embedding:WorkerPipe=p-1", @"--Embedding:ModelDir=C:\models\e5", "--Embedding:Threads=3",
            "--Embedding:Pooling=CLS", "--Embedding:WatchParent=true"
        ]).Build());

        Assert.Equal(new WorkerOptions("p-1", @"C:\models\e5", Threads: 3, Pooling: PoolingKind.Cls, WatchParent: true),
            options);
        Assert.Equal(new WorkerOptions(WorkerOptions.DefaultPipe, null),
            WorkerOptions.From(new ConfigurationBuilder().Build()));
        var defaults = new WorkerOptions("p", null);
        Assert.Equal((2, 32, 400_000, 4, 512),
            (defaults.Threads, defaults.BatchSize, defaults.MaxBatchChars, defaults.MaxWaitingCalls,
                defaults.MaxInputTokens));
    }

    [Fact]
    public void MeanPool_IgnoresPaddedTokens_Normalises()
    {
        // two texts of three tokens, vectors of two values; the second text's last two tokens are padding
        float[] hidden = [1, 0, 3, 4, 2, 2, /* text 2 */ 0, 5, 100, 100, -100, 7];
        long[] mask = [1, 1, 1, 1, 0, 0];

        var first = Pooling.Mean(hidden, mask, 0, 3, 2);
        var second = Pooling.Mean(hidden, mask, 1, 3, 2);

        Assert.Equal([2f, 2f], first);
        Assert.Equal([0f, 5f], second);
        Assert.True(Pooling.Normalise(first));
        Assert.Equal(MathF.Sqrt(0.5f), first[0], 5);
        Assert.Equal(MathF.Sqrt(0.5f), first[1], 5);
        Assert.True(Pooling.Normalise(second));
        Assert.Equal([0f, 1f], second);
    }

    [Fact]
    public void ZeroOrNonFiniteVector_IsNoVector()
    {
        float[] zero = [0, 0, 0];
        float[] nan = [1, float.NaN, 0];
        float[] infinite = [1, float.PositiveInfinity, 0];

        Assert.False(Pooling.Normalise(zero));
        Assert.False(Pooling.Normalise(nan));
        Assert.False(Pooling.Normalise(infinite));
        Assert.Equal([1f, float.NaN, 0f], nan);
        Assert.False(Pooling.Normalise(Pooling.Mean([1, 2, 3, 4], [0, 0], 0, 2, 2)));
    }

    [Fact]
    public async Task Service_Embed_VectorsInInputOrder()
    {
        var model = new FakeEmbeddingModel();
        using var service = new EmbedderService(model, new WorkerOptions("p", null));
        string[] texts = ["the kettle is descaled monthly", "builds run with nice", "the kettle is descaled monthly"];

        var reply = await service.EmbedAsync(Request(texts), Ct);

        Assert.Equal(model.Info.Name, reply.Model);
        Assert.Equal(texts.Select(t => model.Vector(t).ToArray()), reply.Vectors.Select(v => v.Values.ToArray()));
        Assert.Empty((await service.EmbedAsync(Request(), Ct)).Vectors);
    }

    [Fact]
    public async Task Service_BadVector_BecomesEmpty_TheRestOfTheBatchStays()
    {
        var nan = new float[32];
        nan[3] = float.NaN;
        float[]? Script(string t)
        {
            if (t.Contains("nan"))
                return nan;
            if (t.Contains("short"))
                return new float[31];
            return t.Contains("infinite") ? [.. Enumerable.Repeat(float.NegativeInfinity, 32)] : null;
        }

        var model = new ScriptedModel(Script);
        using var service = new EmbedderService(model, new WorkerOptions("p", null));

        var reply = await service.EmbedAsync(
            Request("a good text", "the nan text", "the short text", "the infinite text", "another good text"), Ct);

        Assert.Equal([32, 0, 0, 0, 32], reply.Vectors.Select(v => v.Values.Count));
        Assert.Equal(model.Inner.Vector("a good text").ToArray(), reply.Vectors[0].Values.ToArray());
        Assert.Equal(model.Inner.Vector("another good text").ToArray(), reply.Vectors[4].Values.ToArray());
    }

    [Fact]
    public async Task BadVectorThroughTheService_NeverReachesTheStore_TheOtherFactsDo()
    {
        await using var host = await SearchTestHost.CreateAsync();
        var good = await host.FactAsync(host.Personal, host.Home, "The kettle is descaled monthly.");
        var bad = await host.FactAsync(host.Personal, host.Home, "This fact's vector is poisoned.");
        var alsoGood = await host.FactAsync(host.Personal, host.Home, "Builds run with nice on the shared machine.");
        var nan = new float[32];
        nan[0] = float.NaN;
        var model = new ScriptedModel(t => t.Contains("poisoned") ? nan : null);
        using var service = new EmbedderService(model, new WorkerOptions("p", null));
        var refresh = new EmbeddingRefresh(host.Store, new ThroughService(service, model), new Eco());

        var batch = await refresh.RunBatchAsync(8, Ct);

        Assert.Equal(2, batch.Embedded);
        Assert.Equal(bad.Id, Assert.Single(batch.Skipped).FactId);
        var stored = await host.Store.AllAsync(model.Info.Name, Ct);
        Assert.Equal([good.Id, alsoGood.Id], stored.Select(v => v.FactId).Order());
        Assert.All(stored, v => Assert.All(v.Vector.ToArray(), x => Assert.True(float.IsFinite(x))));
        Assert.Equal(0, await refresh.PendingAsync(Ct));
    }

    [Fact]
    public async Task Service_OverTheBatchOrCharCeiling_Refused_ModelNotCalled()
    {
        var model = new ScriptedModel(_ => null);
        using var service = new EmbedderService(model, new WorkerOptions("p", null, BatchSize: 2, MaxBatchChars: 1000));

        var tooMany = await Assert.ThrowsAsync<RpcException>(() => service.EmbedAsync(Request("a", "b", "c"), Ct));
        var tooLong = await Assert.ThrowsAsync<RpcException>(() =>
            service.EmbedAsync(Request(new string('x', 600), new string('y', 401)), Ct));

        Assert.Equal((StatusCode.ResourceExhausted, StatusCode.ResourceExhausted),
            (tooMany.StatusCode, tooLong.StatusCode));
        Assert.Contains("3 texts in one call, at most 2", tooMany.Status.Detail);
        Assert.Contains("1001 characters in one call, at most 1000", tooLong.Status.Detail);
        Assert.Equal(0, model.Calls);
        Assert.Equal(2,
            (await service.EmbedAsync(Request(new string('x', 600), new string('y', 400)), Ct)).Vectors.Count);
    }

    [Fact]
    public async Task Service_OneCallAtATime_TooManyWaiting_Refused()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new SemaphoreSlim(0);
        var inside = 0;
        var most = 0;
        var model = new ScriptedModel(_ => null)
        {
            Before = async _ =>
            {
                most = Math.Max(most, Interlocked.Increment(ref inside));
                entered.Release();
                await release.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
                Interlocked.Decrement(ref inside);
            }
        };
        using var service = new EmbedderService(model, new WorkerOptions("p", null, MaxWaitingCalls: 1));

        var running = service.EmbedAsync(Request("first"), Ct);
        Assert.True(await entered.WaitAsync(TestTimeouts.Hang, Ct));
        var waiting = service.EmbedAsync(Request("second"), Ct);
        var refused = await Assert.ThrowsAsync<RpcException>(() => service.EmbedAsync(Request("third"), Ct));
        release.SetResult();
        await Task.WhenAll(running, waiting).WaitAsync(TestTimeouts.Hang, Ct);

        Assert.Equal(StatusCode.ResourceExhausted, refused.StatusCode);
        Assert.Contains("busy", refused.Status.Detail);
        Assert.Equal((2, 1), (model.Calls, most));
        Assert.Single((await service.EmbedAsync(Request("fourth"), Ct)).Vectors);
        entered.Dispose();
    }

    [Fact]
    public void Service_Info_SaysModelAndProtocol()
    {
        using var service = new EmbedderService(new FakeEmbeddingModel("e5-test", 48), new WorkerOptions("p", null));

        var info = service.Info();

        Assert.Equal(("e5-test", 48, 512, EmbedderProtocol.Version),
            (info.Model, info.Dimensions, info.MaxInputTokens, info.Protocol));
        Assert.True(EmbedderProtocol.Version > 0); // 0 is what a worker without the field answers: never a version
    }

    [Fact]
    public void Onnx_UnloadableModel_Unavailable_NotACrash()
    {
        var notAModel = Assert.Throws<EmbeddingUnavailableException>(() =>
            OnnxEmbeddingModel.Load(
                new WorkerOptions("p", ModelDir("garbage", true, EmbeddingModelDirectory.VocabFile))));
        var notPieces = Assert.Throws<EmbeddingUnavailableException>(() =>
            OnnxEmbeddingModel.Load(new WorkerOptions("p",
                ModelDir("garbage-sp", true, EmbeddingModelDirectory.SentencePieceFile))));

        Assert.Contains("model.onnx' cannot be loaded", notAModel.Message);
        Assert.Contains("sentencepiece.bpe.model' cannot be loaded", notPieces.Message);
    }

    [Fact]
    public void Onnx_PrefixFillingTheInput_RefusedBeforeTheModelIsOpened()
    {
        // the real WordPiece tokenizer counts the prefix; the model file is no model, so a load that got past the check would say so
        var dir = ModelDir("prefix", true, EmbeddingModelDirectory.VocabFile);

        var tight = Assert.Throws<EmbeddingUnavailableException>(() =>
            OnnxEmbeddingModel.Load(new WorkerOptions("p", dir, MaxInputTokens: 20,
                QueryPrefix: "the kettle is descaled ")));
        var roomy = Assert.Throws<EmbeddingUnavailableException>(() =>
            OnnxEmbeddingModel.Load(new WorkerOptions("p", dir, MaxInputTokens: 22,
                QueryPrefix: "the kettle is descaled ")));

        Assert.Equal(
            "Embedding:QueryPrefix leaves 14 of the 20 input tokens (Embedding:MaxInputTokens) for the text; at least 16 must remain",
            tight.Message);
        Assert.Contains("model.onnx' cannot be loaded", roomy.Message);
    }

    [Fact]
    public async Task Onnx_RealModel_EmbedsNormalised()
    {
        var dir = Environment.GetEnvironmentVariable(ModelDirVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(dir),
            $"set {ModelDirVariable} to a local model directory (model.onnx and vocab.txt or sentencepiece.bpe.model)");
        using var model = OnnxEmbeddingModel.Load(new WorkerOptions("p", dir));
        string[] texts =
        [
            "The kettle is descaled monthly.", "Чайник очищують від накипу щомісяця.",
            "Builds run with nice on the shared machine, because others build at the same time."
        ];

        var batch = await model.EmbedAsync(texts, EmbedRole.Passage, Ct);
        var alone = await model.EmbedAsync([texts[0]], EmbedRole.Passage, Ct);

        Assert.Equal(3, batch.Count);
        Assert.All(batch, v =>
        {
            Assert.Equal(model.Info.Dimensions, v.Length);
            Assert.Equal(1.0, Math.Sqrt(v.ToArray().Sum(x => (double)x * x)), 3);
        });
        Assert.True(TensorPrimitives.Dot(batch[0].Span, alone[0].Span) > 0.999f);
        // the two sentences about the kettle are closer than the kettle and the builds (only a multilingual model passes this)
        Assert.True(TensorPrimitives.Dot(batch[0].Span, batch[1].Span) >
                    TensorPrimitives.Dot(batch[0].Span, batch[2].Span));
    }

    [Fact]
    public async Task Refresh_WhileTheModelRuns_AnotherWriteLands()
    {
        await using var host = await SearchTestHost.CreateAsync();
        var fact = await host.FactAsync(host.Personal, host.Home, "The kettle is descaled monthly.");
        string? written = null;
        // the model call takes as long as another write needs: were the writer held across it, that write would never land
        var model = new ScriptedModel(_ => null)
        {
            Before = async _ =>
                written = (await host.TaskAsync("HOME", "written while the model ran")
                    .WaitAsync(TestTimeouts.Hang, Ct)).DisplayId
        };

        var embedded = await new EmbeddingRefresh(host.Store, model, new Eco()).RunOnceAsync(8, Ct);

        Assert.Equal((1, "HOME-1"), (embedded, written));
        Assert.Equal(fact.Id, Assert.Single(await host.Store.AllAsync(model.Info.Name, Ct)).FactId);
    }

    [Fact]
    public async Task Job_EcoTurnsOnBetweenBatches_StopsAfterTheBatch()
    {
        await using var host = await SearchTestHost.CreateAsync();
        for (var i = 0; i < 5; i++)
            await host.FactAsync(host.Personal, host.Home, $"The kettle on shelf {i} is descaled monthly.");
        var eco = new Eco();
        var model = new ScriptedModel(_ => null);
        model.Before = _ =>
        {
            eco.Paused = true;
            return Task.CompletedTask;
        };
        var refresh = new EmbeddingRefresh(host.Store, model, eco);

        var outcome = await new EmbedJob(refresh, host.Db.Time, 2).RunAsync(null, Ct);

        Assert.Equal("2 facts embedded, then paused (emergency or unreadable flag)", outcome.Detail);
        Assert.Equal(1, model.Calls);
        Assert.Equal(2, (await host.Store.AllAsync(model.Info.Name, Ct)).Count);
        eco.Paused = false;
        model.Before = null;
        Assert.Equal("3 facts embedded", (await new EmbedJob(refresh, host.Db.Time, 2).RunAsync(null, Ct)).Detail);
        Assert.Equal(3, model.Calls);
    }

    [Fact]
    public async Task Job_AlreadyRunning_SecondRunDoesNothing()
    {
        await using var host = await SearchTestHost.CreateAsync();
        await host.FactAsync(host.Personal, host.Home, "The kettle is descaled monthly.");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = new ScriptedModel(_ => null)
        {
            Before = async _ =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
            }
        };
        var job = new EmbedJob(new EmbeddingRefresh(host.Store, model, new Eco()), host.Db.Time);

        var first = job.RunAsync(null, Ct);
        await entered.Task.WaitAsync(TestTimeouts.Hang, Ct);
        var second = await job.RunAsync(null, Ct);
        release.SetResult();

        Assert.Equal("already running", second.Detail);
        Assert.Equal("1 facts embedded", (await first.WaitAsync(TestTimeouts.Hang, Ct)).Detail);
        Assert.Equal(1, model.Calls);
        Assert.Equal("0 facts embedded", (await job.RunAsync(null, Ct)).Detail);
    }

    /// <summary>
    ///     A SentencePiece model file built here (no download): a unigram model of the XLM-RoBERTa id layout - 0 &lt;unk&gt;,
    ///     1 &lt;s&gt;, 2 &lt;/s&gt; - then whole words and single characters.
    /// </summary>
    private static byte[] SentencePieceModel()
    {
        (string Piece, float Score, int Type)[] pieces =
        [
            ("<unk>", 0, 2), ("<s>", 0, 3), ("</s>", 0, 3), ("\u2581the", -1, 1), ("\u2581kettle", -1, 1),
            ("\u2581", -2, 1),
            ("t", -5, 1), ("h", -5, 1), ("e", -5, 1), ("k", -5, 1), ("l", -5, 1)
        ];
        using var buffer = new MemoryStream();
        using var o = new CodedOutputStream(buffer);
        foreach (var (piece, score, type) in pieces)
        {
            using var one = new MemoryStream();
            using var p = new CodedOutputStream(one);
            p.WriteTag(1, WireFormat.WireType.LengthDelimited);
            p.WriteString(piece);
            p.WriteTag(2, WireFormat.WireType.Fixed32);
            p.WriteFloat(score);
            p.WriteTag(3, WireFormat.WireType.Varint);
            p.WriteEnum(type);
            p.Flush();
            o.WriteTag(1, WireFormat.WireType.LengthDelimited);
            o.WriteBytes(ByteString.CopyFrom(one.ToArray()));
        }

        using (var trainer = new MemoryStream())
        {
            using var tr = new CodedOutputStream(trainer);
            tr.WriteTag(3, WireFormat.WireType.Varint);
            tr.WriteEnum(1); // UNIGRAM
            tr.WriteTag(4, WireFormat.WireType.Varint);
            tr.WriteInt32(pieces.Length);
            tr.Flush();
            o.WriteTag(2, WireFormat.WireType.LengthDelimited);
            o.WriteBytes(ByteString.CopyFrom(trainer.ToArray()));
        }

        using (var normalizer = new MemoryStream())
        {
            using var n = new CodedOutputStream(normalizer);
            n.WriteTag(1, WireFormat.WireType.LengthDelimited);
            n.WriteString("identity");
            n.WriteTag(3, WireFormat.WireType.Varint);
            n.WriteBool(true); // add_dummy_prefix
            n.WriteTag(4, WireFormat.WireType.Varint);
            n.WriteBool(true); // remove_extra_whitespaces
            n.WriteTag(5, WireFormat.WireType.Varint);
            n.WriteBool(true); // escape_whitespaces
            n.Flush();
            o.WriteTag(3, WireFormat.WireType.LengthDelimited);
            o.WriteBytes(ByteString.CopyFrom(normalizer.ToArray()));
        }

        o.Flush();
        return buffer.ToArray();
    }

    private ITextTokenizer Tokenizer(string file, byte[] content)
    {
        var dir = ModelDir($"tok-{Guid.NewGuid():N}");
        File.WriteAllBytes(Path.Combine(dir, file), content);
        return TextTokenizers.Load(EmbeddingModelDirectory.Resolve(dir), true);
    }

    [Fact]
    public void WordPiece_StartAndEndTokens_TruncatedWithinTheLimit()
    {
        var bert = Tokenizer(EmbeddingModelDirectory.VocabFile, Encoding.UTF8.GetBytes(Vocab));

        Assert.Equal([2L, 5, 6, 7, 8, 3], bert.Encode("The kettle is descaled", 512));
        Assert.Equal([2L, 5, 6, 3], bert.Encode("The kettle is descaled", 4));
        Assert.Equal([2L, 1, 3], bert.Encode("zzz", 512));
        Assert.Equal(0L, bert.PaddingId);
    }

    [Fact]
    public void SentencePiece_XlmRobertaIdShift_StartEndUnknown_Truncated()
    {
        var pieces = Tokenizer(EmbeddingModelDirectory.SentencePieceFile, SentencePieceModel());

        // SentencePiece ids 3 (the) and 4 (kettle) move up by one; <s> = 0 and </s> = 2 around them
        Assert.Equal([0L, 4, 5, 2], pieces.Encode("the kettle", 512));
        Assert.Equal([0L, 4, 2], pieces.Encode("the kettle", 3));
        Assert.Equal([0L, 2], pieces.Encode("the kettle", 2));
        // a piece the model does not know is <unk> = 3 in the model's ids, never SentencePiece's 0 moved up
        var unknown = pieces.Encode("zzz", 512);
        Assert.Equal((0L, 2L), (unknown[0], unknown[^1]));
        Assert.Contains(3L, unknown);
        Assert.DoesNotContain(1L, unknown);
        Assert.Equal(1L, pieces.PaddingId);
    }

    [Fact]
    public void ModelDirectory_AJunctionToALocalDirectory_IsResolvedAndAccepted()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "junctions are a Windows feature");
        var target = ModelDir("target", true, EmbeddingModelDirectory.VocabFile);
        var link = Path.Combine(_root, "link");
        Directory.CreateSymbolicLink(link, target);

        Assert.Equal(TokenizerKind.WordPiece, EmbeddingModelDirectory.Resolve(link).Kind);
    }

    private sealed class ScriptedModel(Func<string, float[]?> script) : IEmbeddingModel
    {
        public FakeEmbeddingModel Inner { get; } = new();
        public int Calls { get; private set; }
        public Func<IReadOnlyList<string>, Task>? Before { get; set; }
        public EmbeddingModelInfo Info => Inner.Info;

        public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
            CancellationToken ct)
        {
            Calls++;
            if (Before is not null)
                await Before(texts);
            return [.. texts.Select(t => script(t) is { } v ? v : Inner.Vector(t))];
        }
    }

    private sealed class ThroughService(EmbedderService service, IEmbeddingModel model) : IEmbeddingModel
    {
        public EmbeddingModelInfo Info => model.Info;

        public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
            CancellationToken ct)
        {
            var request = new EmbedRequest
            { Role = role == EmbedRole.Query ? EmbedTextRole.Query : EmbedTextRole.Passage };
            request.Texts.AddRange(texts);
            return
            [
                .. (await service.EmbedAsync(request, ct)).Vectors.Select(v =>
                    (ReadOnlyMemory<float>)v.Values.ToArray())
            ];
        }
    }

    private sealed class Eco : IEcoSignal
    {
        public bool Paused { get; set; }
    }
}