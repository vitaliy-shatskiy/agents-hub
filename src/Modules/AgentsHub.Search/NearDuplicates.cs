using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics.Tensors;
using System.Text.RegularExpressions;
using AgentsHub.Memory;
using AgentsHub.Search.Embeddings;

namespace AgentsHub.Search;

public sealed record NearDuplicate(long FactId, float Cosine);

public sealed record NearCandidate(long FactId, string Text, float Cosine);

/// <summary><see cref="NotRun"/> says why the vector check did not run; the add then goes through.</summary>
public sealed record NearCheck(NearDuplicate? Duplicate, string? NotRun)
{
    public static NearCheck None { get; } = new(null, null);
}

/// <summary>
/// The vector and rare-token layers of the duplicate check on a fact add: a near duplicate is a live fact of the same organisation
/// and type whose cosine reaches the threshold and that no rare token tells apart. No LLM.
/// </summary>
/// <remarks>Fail open: no model or index, a failure or a run past <see cref="DefaultCap"/> lets the add through.</remarks>
public sealed partial class NearDuplicates
{
    /// <summary>A token in at most this many other live facts of the organisation is rare.</summary>
    public const int RareDocuments = 20;

    /// <summary>Two facts differing in more tokens than this are one fact reworded: the veto does not apply.</summary>
    public const int MaxEditTokens = 12;

    private const int Nearest = 10;

    public static readonly TimeSpan DefaultCap = TimeSpan.FromSeconds(3);

    /// <summary>Split characters; a path, an id, a number, a version or a hash keeps its inner <c>. - / \ : _ #</c>.</summary>
    private static readonly char[] Separators =
    [
        ' ', '\t', '\r', '\n', '`', '*', '"', '\'', '(', ')', '[', ']', '{', '}', '<', '>', ',', ';', '!', '?', '|',
        '=', '+',
        '—', '–', '·', ' '
    ];

    /// <summary>Trimmed from a token's ends: sentence punctuation, never an identifier's inside.</summary>
    private static readonly char[] Edges = ['.', ':', '-', '/', '\\', '#', '~', '_'];

    private readonly TimeSpan _cap;
    private readonly IVectorIndex? _index;

    private readonly IMemoryService _memory;
    private readonly IEmbeddingModel? _model;
    private readonly double _threshold;
    private readonly TimeProvider _time;

    /// <param name="model">Null while none is configured: the layer does not run.</param>
    /// <param name="index">The vector index of <paramref name="model"/>.</param>
    public NearDuplicates(IMemoryService memory, IEmbeddingModel? model, IVectorIndex? index,
        double threshold = SimilarFacts.DefaultThreshold,
        TimeSpan? cap = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        if (threshold is <= 0 or > 1 || double.IsNaN(threshold))
            throw new ArgumentOutOfRangeException(nameof(threshold), "the threshold is a cosine in (0, 1]");
        _memory = memory;
        _model = model;
        _index = index;
        _threshold = threshold;
        _cap = cap ?? DefaultCap;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The live fact of <paramref name="orgId"/> that <paramref name="f"/> nearly repeats, if any.</summary>
    /// <param name="orgId">The organisation the fact will be stored in.</param>
    public async Task<NearCheck> FindAsync(long orgId, NewFact f, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (_model is null || _index is null)
            return new NearCheck(null, "no embedding model is configured on this hub (Embedding:Enabled)");
        // the work past the cap is cancelled too; WaitAsync holds the cap for a step that does not watch its token
        using var timeout = new CancellationTokenSource(_cap, _time);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            return await FindCoreAsync(orgId, f, _model, _index, limit.Token).WaitAsync(_cap, _time, ct)
                .ConfigureAwait(false);
        }
        catch (EmbeddingUnavailableException ex)
        {
            return new NearCheck(null, ex.Message);
        }
        catch (Exception ex) when (ex is TimeoutException ||
                                   (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return new NearCheck(null,
                string.Create(CultureInfo.InvariantCulture, $"it took longer than {_cap.TotalSeconds:0.#} s"));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                       or ArgumentException)
        {
            // the index failed (a build, a read, a dimension mismatch): the family find fails soft on (HybridSearchService); the add goes through
            return new NearCheck(null, "the vector index failed: " + ex.Message);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // anything else (a database read, a bug): the add goes through and says why; only the caller's cancellation propagates
            return new NearCheck(null, $"the check failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task<NearCheck> FindCoreAsync(long orgId, NewFact f, IEmbeddingModel model, IVectorIndex index,
        CancellationToken ct)
    {
        // an empty index wakes no worker
        if (await index.CountAsync(ct).ConfigureAwait(false) == 0)
            return NearCheck.None;
        var text = FactEmbeddingStore.EmbeddingText(f.Text, f.Why, f.HowToApply);
        var vector = (await model.EmbedAsync([text], EmbedRole.Passage, ct).ConfigureAwait(false))[0];
        var candidates = new List<NearCandidate>();
        foreach (var hit in await index.SearchAsync(vector, Nearest, [orgId], ct).ConfigureAwait(false))
        {
            if (hit.Score < _threshold)
                continue;
            // the index knows liveness as of its last build: the fact itself says whether it still pairs with the new one
            var other = await _memory.GetFactAsync(new FactRef(hit.FactId), ct).ConfigureAwait(false);
            // an organisation-wide fact (no project) holds in every project: a project's copy of it repeats it
            if (other.ValidTo is null && other.OrgId == orgId && other.Type == f.Type &&
                (other.ProjectId is null || other.ProjectId == f.ProjectId))
                candidates.Add(new NearCandidate(other.Id,
                    FactEmbeddingStore.EmbeddingText(other.Text, other.Why, other.HowToApply), hit.Score));
        }

        if (candidates.Count == 0)
            return NearCheck.None;
        var tokens = Tokens(text);
        var wanted = candidates.SelectMany(c => Tokens(c.Text).SymmetricExcept(tokens))
            .ToHashSet(StringComparer.Ordinal);
        var counts = wanted.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
        foreach (var live in await _memory.LiveTextsAsync(orgId, ct).ConfigureAwait(false))
            foreach (var t in Tokens(live))
                if (counts.TryGetValue(t, out var n))
                    counts[t] = n + 1;
        return new NearCheck(Decide(tokens, candidates, _threshold, t => counts.GetValueOrDefault(t)), null);
    }

    /// <summary>Vectors are L2-normalised, so the cosine is the dot product; document frequencies exclude the new fact.</summary>
    public static NearDuplicate? Decide(string text, ReadOnlySpan<float> vector,
        IEnumerable<(long FactId, string Text, ReadOnlyMemory<float> Vector)> stored,
        double threshold, Func<string, int> documents)
    {
        ArgumentNullException.ThrowIfNull(stored);
        var candidates = new List<NearCandidate>();
        foreach (var (id, other, v) in stored)
            candidates.Add(new NearCandidate(id, other, TensorPrimitives.Dot(vector, v.Span)));
        return Decide(Tokens(text), candidates, threshold, documents);
    }

    /// <summary>
    /// The best candidate at or above <paramref name="threshold"/> that no rare token tells apart from the new fact, if any.
    /// Dates, paths and links are ignored in the difference: a copy changing only them is still a duplicate.
    /// </summary>
    /// <param name="documents">How many other live facts of the organisation hold a token.</param>
    public static NearDuplicate? Decide(IReadOnlySet<string> tokens, IReadOnlyList<NearCandidate> candidates,
        double threshold, Func<string, int> documents)
    {
        return DecideAll(tokens, candidates, threshold, documents).FirstOrDefault();
    }

    /// <summary>Every candidate <see cref="Decide(IReadOnlySet{string}, IReadOnlyList{NearCandidate}, double, Func{string, int})"/> would accept, by cosine then id.</summary>
    public static IEnumerable<NearDuplicate> DecideAll(IReadOnlySet<string> tokens,
        IReadOnlyList<NearCandidate> candidates, double threshold,
        Func<string, int> documents)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(documents);
        return DecideAllCore(tokens, candidates, threshold, documents);
    }

    private static IEnumerable<NearDuplicate> DecideAllCore(IReadOnlySet<string> tokens,
        IReadOnlyList<NearCandidate> candidates, double threshold,
        Func<string, int> documents)
    {
        foreach (var c in candidates.Where(c => c.Cosine >= threshold).OrderByDescending(c => c.Cosine)
                     .ThenBy(c => c.FactId))
        {
            var diff = Tokens(c.Text).SymmetricExcept(tokens);
            // dates, paths and links mark a newer copy of the same fact; they still count as edits
            var telling = diff.Where(t => !DatePathOrLink().IsMatch(t)).ToList();
            // numbers and options alone make another fact (step 3 / step 5, -D / -d), however common
            var vetoed = telling.Count > 0 && (telling.All(IsExact) || telling.Any(t => documents(t) <= RareDocuments));
            if (diff.Count == 0 || diff.Count > MaxEditTokens || !vetoed)
                yield return new NearDuplicate(c.FactId, c.Cosine);
        }
    }

    /// <summary>
    /// Distinct tokens, lower-cased; an identifier stays one token. A digit is a token whatever its length, and an option keeps
    /// its dashes and case (<c>-D</c> and <c>-d</c> differ).
    /// </summary>
    [SuppressMessage("Globalization", "CA1308",
        Justification = "tokens compare case-insensitively; lower-case is the fold")]
    public static IReadOnlySet<string> Tokens(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in text.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (IsOptionLike(raw.TrimEnd(Edges)))
            {
                tokens.Add(raw.TrimEnd(Edges));
                continue;
            }

            var t = raw.ToLowerInvariant().Trim(Edges);
            if (t.Length >= 2 || (t.Length == 1 && char.IsAsciiDigit(t[0])))
                tokens.Add(t);
        }

        return tokens;
    }

    /// <summary>A difference in such a token alone makes another fact: a number or an option.</summary>
    private static bool IsExact(string token)
    {
        return token[0] == '-' || token.All(char.IsAsciiDigit);
    }

    /// <summary>A token the veto ignores: a date, a path or a link. A bare file name, a version and a count are not ignored.</summary>
    [GeneratedRegex(
        @"^(\d{4}-(0[1-9]|1[0-2])(-(0[1-9]|[12]\d|3[01]))?|(0?[1-9]|[12]\d|3[01])\.(0?[1-9]|1[0-2])\.\d{4}|(0[1-9]|[12]\d|3[01])\.(0[1-9]|1[0-2])|(?=.*[a-z]).*[/\\].*|www\..+)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex DatePathOrLink();

    private static bool IsOptionLike(string t)
    {
        var rest = t.StartsWith("--", StringComparison.Ordinal) ? t[2..] : t.StartsWith('-', StringComparison.Ordinal) ? t[1..] : "";
        return rest.Length > 0 && char.IsAsciiLetterOrDigit(rest[0]);
    }
}

internal static class TokenSets
{
    public static HashSet<string> SymmetricExcept(this IReadOnlySet<string> a, IReadOnlySet<string> b)
    {
        var diff = new HashSet<string>(a, StringComparer.Ordinal);
        diff.SymmetricExceptWith(b);
        return diff;
    }
}