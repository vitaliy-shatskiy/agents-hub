using AgentsHub.Search.Embeddings;
using Microsoft.ML.OnnxRuntime;
using SessionOptions = Microsoft.ML.OnnxRuntime.SessionOptions;

namespace AgentsHub.Worker.Indexer;

/// <summary>
/// An ONNX sentence-embedding model on the CPU (D97), loaded from a local directory; nothing here opens a connection.
/// Vectors are scaled to length 1; a text whose vector cannot be gets an empty one, and the rest of the batch is kept.
/// </summary>
internal sealed class OnnxEmbeddingModel : IEmbeddingModel, IDisposable
{
    private const string Ids = "input_ids";
    private const string Mask = "attention_mask";
    private const string Types = "token_type_ids";

    // decoder exports (Qwen3-Embedding) also take token positions, and a per-layer cache that stays empty here
    private const string Positions = "position_ids";

    private const string PastPrefix = "past_key_values.";

    private const string SentenceOutput = "sentence_embedding";

    /// <summary>The fewest tokens a prefix must leave for the text within WorkerOptions.MaxInputTokens.</summary>
    public const int MinTextTokens = 16;

    private readonly string _output;
    private readonly (string Name, int[] Shape)[] _past;
    private readonly PoolingKind _pooling;

    private readonly bool _positions;
    private readonly EmbeddingRecipe _recipe;
    private readonly Lock _run = new();

    private readonly InferenceSession _session;
    private readonly ITextTokenizer _tokenizer;
    private readonly bool _typeIds;

    private OnnxEmbeddingModel(InferenceSession session, ITextTokenizer tokenizer, EmbeddingModelInfo info,
        WorkerOptions options)
    {
        _session = session;
        _tokenizer = tokenizer;
        _pooling = options.Pooling;
        _recipe = options.Recipe;
        _typeIds = session.InputMetadata.ContainsKey(Types);
        _positions = session.InputMetadata.ContainsKey(Positions);
        _past = [.. session.InputMetadata.Where(i => IsPast(i.Key)).Select(i => (i.Key, i.Value.Dimensions))];
        _output = Output(session);
        Info = info;
    }

    public void Dispose()
    {
        _session.Dispose();
    }

    public EmbeddingModelInfo Info { get; }

    public Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
        CancellationToken ct)
    {
        return texts.Count == 0
            ? Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>([])
            : Task.Run(() => Embed(texts, role, ct), ct);
    }

    // an export that pools inside the graph (EmbeddingGemma) names that output: its token vectors are not the embedding
    private static string Output(InferenceSession session)
    {
        return session.OutputNames.Contains(SentenceOutput, StringComparer.Ordinal)
            ? SentenceOutput
            : session.OutputNames[0];
    }

    private static bool IsPast(string input)
    {
        return input.StartsWith(PastPrefix, StringComparison.Ordinal);
    }

    // an empty cache: the first size is the batch, every other open size 0
    internal static long[] EmptyPastShape(IReadOnlyList<int> declared, int rows)
    {
        var shape = new long[declared.Count];
        for (var i = 0; i < shape.Length; i++)
            shape[i] = i == 0 ? rows : declared[i] < 0 ? 0 : declared[i];
        return shape;
    }

    /// <exception cref="EmbeddingUnavailableException">The model cannot be loaded or does not fit the options.
    ///     Never another exception.</exception>
    public static OnnxEmbeddingModel Load(WorkerOptions options)
    {
        var files = EmbeddingModelDirectory.Resolve(options.ModelDir);
        var tokenizer = TextTokenizers.Load(files, options.Lowercase);
        CheckPrefixRoom(tokenizer, options, options.MaxInputTokens);
        InferenceSession? session = null;
        try
        {
            OrtEnv.Instance().DisableTelemetryEvents();
            using var so = new SessionOptions
            {
                IntraOpNumThreads = options.Threads,
                InterOpNumThreads = 1,
                ExecutionMode = ExecutionMode.ORT_SEQUENTIAL
            };
            so.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
            session = new InferenceSession(files.Model, so);
            var unknown = session.InputNames.Where(n => n is not (Ids or Mask or Types or Positions)
                                                        && !(IsPast(n) && session.InputMetadata[n].ElementType ==
                                                            typeof(float))).ToList();
            if (unknown.Count > 0 || !session.InputMetadata.ContainsKey(Ids) ||
                !session.InputMetadata.ContainsKey(Mask))
                throw new EmbeddingUnavailableException(
                    $"the model '{files.Model}' takes the inputs {string.Join(", ", session.InputNames)}; a text model takes {Ids}, {Mask} and optionally {Types}");
            var shape = session.OutputMetadata[Output(session)].Dimensions;
            var own = shape.Length is 2 or 3 && shape[^1] > 0 ? shape[^1] : 0;
            if (own == 0 && options.Dimensions == 0)
                throw new EmbeddingUnavailableException(
                    $"the model '{files.Model}' does not say its vector size: set Embedding:Dimensions");
            if (own != 0 && options.Dimensions != 0 && own != options.Dimensions)
                throw new EmbeddingUnavailableException(
                    $"the model '{files.Model}' gives vectors of {own} values, Embedding:Dimensions says {options.Dimensions}");
            // the stored name carries the prefixes and the pooling: a change of either is a model change
            var name = options.Recipe.KeyFor(options.ModelName ?? Path.GetFileName(files.Directory));
            var info = new EmbeddingModelInfo(name, own != 0 ? own : options.Dimensions, options.MaxInputTokens);
            var model = new OnnxEmbeddingModel(session, tokenizer, info, options);
            session = null;
            return model;
        }
        catch (Exception ex) when (ex is OnnxRuntimeException or IOException or UnauthorizedAccessException
                                       or DllNotFoundException
                                       or BadImageFormatException or TypeInitializationException
                                       or EntryPointNotFoundException)
        {
            throw new EmbeddingUnavailableException($"the model '{files.Model}' cannot be loaded: {ex.Message}", ex);
        }
        finally
        {
            session?.Dispose();
        }
    }

    /// <summary>Refuses a prefix so long that every text would be cut to nearly the same row.</summary>
    /// <exception cref="EmbeddingUnavailableException">Such a prefix, named by its key.</exception>
    internal static void CheckPrefixRoom(ITextTokenizer tokenizer, WorkerOptions options, int maxTokens)
    {
        foreach (var (key, prefix) in new[]
                     { ("QueryPrefix", options.QueryPrefix), ("PassagePrefix", options.PassagePrefix) })
        {
            if (prefix.Length == 0)
                continue;
            // the row holds the start and end tokens, which a text's row holds too
            var room = maxTokens - tokenizer.Encode(prefix, maxTokens).Length;
            if (room < MinTextTokens)
                throw new EmbeddingUnavailableException(
                    $"Embedding:{key} leaves {Math.Max(0, room)} of the {maxTokens} input tokens (Embedding:MaxInputTokens) for the text; at least {MinTextTokens} must remain");
        }
    }

    /// <summary>The prefix goes before each text and counts toward maxTokens, as do the start and end tokens.</summary>
    internal static long[][] Tokenize(ITextTokenizer tokenizer, EmbeddingRecipe recipe, IReadOnlyList<string> texts,
        EmbedRole role, int maxTokens,
        CancellationToken ct)
    {
        var rows = new long[texts.Count][];
        for (var i = 0; i < rows.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            rows[i] = tokenizer.Encode(recipe.Apply(role, texts[i]), maxTokens);
        }

        return rows;
    }

    private IReadOnlyList<ReadOnlyMemory<float>> Embed(IReadOnlyList<string> texts, EmbedRole role,
        CancellationToken ct)
    {
        var rows = Tokenize(_tokenizer, _recipe, texts, role, Info.MaxInputTokens, ct);
        var tokens = Math.Max(1, rows.Max(r => r.Length));
        var ids = new long[rows.Length * tokens];
        var mask = new long[ids.Length];
        Array.Fill(ids, _tokenizer.PaddingId);
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i].CopyTo(ids, i * tokens);
            Array.Fill(mask, 1, i * tokens, rows[i].Length);
        }

        long[] shape = [rows.Length, tokens];
        using var idsValue = OrtValue.CreateTensorValueFromMemory(ids, shape);
        using var maskValue = OrtValue.CreateTensorValueFromMemory(mask, shape);
        using var typesValue = _typeIds ? OrtValue.CreateTensorValueFromMemory(new long[ids.Length], shape) : null;
        var inputs = new Dictionary<string, OrtValue>(3, StringComparer.Ordinal)
        { [Ids] = idsValue, [Mask] = maskValue };
        if (typesValue is not null)
            inputs[Types] = typesValue;
        var extra = new List<OrtValue>();
        using var dispose = new DisposeAll(extra);
        if (_positions)
        {
            var positions = new long[ids.Length];
            for (var i = 0; i < positions.Length; i++)
                positions[i] = i % tokens;
            extra.Add(inputs[Positions] = OrtValue.CreateTensorValueFromMemory(positions, shape));
        }

        foreach (var (name, declared) in _past)
            extra.Add(inputs[name] =
                OrtValue.CreateTensorValueFromMemory(Array.Empty<float>(), EmptyPastShape(declared, rows.Length)));
        using var options = new RunOptions();
        // without arena shrinkage the worker keeps its largest batch's activations for good
        options.AddRunConfigEntry("memory.enable_memory_arena_shrinkage", "cpu:0");
        using var stop = ct.Register(() => options.Terminate = true);
        var vectors = new ReadOnlyMemory<float>[rows.Length];
        // one run at a time: the thread cap is the session's, and two runs would double it
        lock (_run)
        {
            using var outputs = _session.Run(options, inputs, [_output]);
            var outShape = outputs[0].GetTensorTypeAndShape().Shape;
            var data = outputs[0].GetTensorDataAsSpan<float>();
            var d = Info.Dimensions;
            var perToken = outShape.Length == 3 && outShape[0] == rows.Length && outShape[1] == tokens &&
                           outShape[2] == d;
            var perText = outShape.Length == 2 && outShape[0] == rows.Length && outShape[1] == d;
            if (!perToken && !perText)
                throw new InvalidOperationException(
                    $"the model answered a tensor of shape [{string.Join(", ", outShape)}] for {rows.Length} texts of {tokens} tokens and vectors of {d} values");
            for (var i = 0; i < rows.Length; i++)
            {
                var v = perText ? data.Slice(i * d, d).ToArray() : Pooling.Pool(_pooling, data, mask, i, tokens, d);
                vectors[i] = Pooling.Normalise(v) ? v : ReadOnlyMemory<float>.Empty;
            }
        }

        return vectors;
    }

    private sealed class DisposeAll(List<OrtValue> values) : IDisposable
    {
        public void Dispose()
        {
            foreach (var v in values)
                v.Dispose();
        }
    }
}