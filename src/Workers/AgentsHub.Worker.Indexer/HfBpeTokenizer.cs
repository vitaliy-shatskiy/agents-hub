using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgentsHub.Worker.Indexer;

/// <summary>
/// A byte-pair tokenizer read from a Hugging Face tokenizer.json, for models that ship no other tokenizer file.
/// It reads only the parts such models use and refuses any other by name. A row is cut on the right, template
/// tokens kept.
/// </summary>
internal sealed class HfBpeTokenizer : ITextTokenizer
{
    private const int CacheLimit = 200_000;
    private const int CachedWordLength = 48;

    private static readonly Regex ByteLevelWords = new(
        @"'s|'t|'re|'ve|'m|'ll|'d| ?\p{L}+| ?\p{N}+| ?[^\s\p{L}\p{N}]+|\s+(?!\S)|\s+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly char[] ByteToChar = ByteTable();
    private readonly Dictionary<char, Added[]> _added;
    private readonly long[] _after;
    private readonly long[] _before;
    private readonly bool _byteFallback;
    private readonly ConcurrentDictionary<string, int[]> _cache = new(StringComparer.Ordinal);
    private readonly bool _fuseUnknown;
    private readonly bool _ignoreMerges;
    private readonly Dictionary<long, (int Rank, int Id)> _merges;
    private readonly Func<string, string> _normalize;
    private readonly Func<List<string>, List<string>> _split;
    private readonly int? _unknown;

    private readonly Dictionary<string, int> _vocab;

    private HfBpeTokenizer(Dictionary<string, int> vocab, Dictionary<long, (int, int)> merges,
        Dictionary<char, Added[]> added, Func<string, string> normalize,
        Func<List<string>, List<string>> split,
        (bool ByteFallback, bool FuseUnknown, bool IgnoreMerges, int? Unknown) model, long[] before, long[] after,
        long padding)
    {
        _vocab = vocab;
        _merges = merges;
        _added = added;
        _normalize = normalize;
        _split = split;
        (_byteFallback, _fuseUnknown, _ignoreMerges, _unknown) = model;
        _before = before;
        _after = after;
        PaddingId = padding;
    }

    public long PaddingId { get; }

    public long[] Encode(string text, int maxTokens)
    {
        ArgumentNullException.ThrowIfNull(text);
        var room = Math.Max(0, maxTokens - _before.Length - _after.Length);
        var ids = new List<int>();
        foreach (var (segment, added) in Segments(text))
        {
            if (ids.Count >= room)
                break;
            if (added is { } id)
            {
                ids.Add(id);
                continue;
            }

            foreach (var word in _split([_normalize(segment)]))
            {
                if (ids.Count >= room)
                    break;
                ids.AddRange(Word(word));
            }
        }

        if (maxTokens < _before.Length + _after.Length)
            return [.. _before.Concat(_after).Take(Math.Max(0, maxTokens))];
        var kept = Math.Min(room, ids.Count);
        var row = new long[_before.Length + kept + _after.Length];
        _before.CopyTo(row, 0);
        for (var i = 0; i < kept; i++)
            row[_before.Length + i] = ids[i];
        _after.CopyTo(row, _before.Length + kept);
        return row;
    }

    /// <summary>
    /// Loads tokenizer.json; the padding id is the file's own, else pad_token of tokenizer_config.json, else 0.
    /// </summary>
    /// <exception cref="NotSupportedException">The file uses a part this tokenizer does not read.</exception>
    /// <exception cref="FormatException">The file is not a tokenizer file.</exception>
    public static HfBpeTokenizer Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = doc.RootElement;
        if (!root.TryGetProperty("model", out var model) || Text(model, "type") != "BPE")
            throw new NotSupportedException(
                $"its model is '{(root.TryGetProperty("model", out var m) ? Text(m, "type") : null)}', not BPE");
        if (Text(model, "continuing_subword_prefix") is { Length: > 0 } ||
            Text(model, "end_of_word_suffix") is { Length: > 0 })
            throw new NotSupportedException("a continuing-subword prefix or an end-of-word suffix is not read");
        if (model.TryGetProperty("dropout", out var dropout) && dropout.ValueKind == JsonValueKind.Number)
            throw new NotSupportedException("a tokenizer with dropout is not read");

        var vocab = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in model.GetProperty("vocab").EnumerateObject())
            vocab[entry.Name] = entry.Value.GetInt32();
        var added = new List<Added>();
        if (root.TryGetProperty("added_tokens", out var addedTokens))
            foreach (var t in addedTokens.EnumerateArray())
            {
                var content = t.GetProperty("content").GetString()!;
                var id = t.GetProperty("id").GetInt32();
                vocab.TryAdd(content, id);
                if (content.Length > 0)
                    added.Add(new Added(content, id, Flag(t, "single_word"), Flag(t, "lstrip"), Flag(t, "rstrip")));
            }

        var merges = new Dictionary<long, (int, int)>();
        var rank = 0;
        foreach (var merge in model.GetProperty("merges").EnumerateArray())
        {
            string a, b;
            if (merge.ValueKind == JsonValueKind.Array)
            {
                (a, b) = (merge[0].GetString()!, merge[1].GetString()!);
            }
            else
            {
                var pair = merge.GetString()!;
                var space = pair.IndexOf(' ', StringComparison.Ordinal);
                (a, b) = (pair[..space], pair[(space + 1)..]);
            }

            if (vocab.TryGetValue(a, out var left) && vocab.TryGetValue(b, out var right) &&
                vocab.TryGetValue(a + b, out var joined))
                merges.TryAdd(Key(left, right), (rank, joined));
            rank++;
        }

        int? unknown = Text(model, "unk_token") is { } unk && vocab.TryGetValue(unk, out var unkId) ? unkId : null;
        var (before, after) = Template(root.TryGetProperty("post_processor", out var post) ? post : default);
        return new HfBpeTokenizer(vocab, merges,
            added.GroupBy(t => t.Content[0])
                .ToDictionary(g => g.Key, g => g.OrderByDescending(t => t.Content.Length).ToArray()),
            Normalizer(root.TryGetProperty("normalizer", out var normalizer) ? normalizer : default),
            PreTokenizer(root.TryGetProperty("pre_tokenizer", out var pre) ? pre : default),
            (Flag(model, "byte_fallback"), Flag(model, "fuse_unk"), Flag(model, "ignore_merges"), unknown),
            before, after, Padding(root, path, vocab));
    }

    private IEnumerable<(string Text, int? Added)> Segments(string text)
    {
        var start = 0;
        var i = 0;
        while (i < text.Length)
        {
            if (!_added.TryGetValue(text[i], out var candidates) || Match(text, i, candidates) is not { } token)
            {
                i++;
                continue;
            }

            var from = i;
            var to = i + token.Content.Length;
            if (token.LeftStrip)
                while (from > start && char.IsWhiteSpace(text[from - 1]))
                    from--;
            if (token.RightStrip)
                while (to < text.Length && char.IsWhiteSpace(text[to]))
                    to++;
            if (from > start)
                yield return (text[start..from], null);
            yield return (token.Content, token.Id);
            start = i = to;
        }

        if (start < text.Length)
            yield return (text[start..], null);
    }

    private static Added? Match(string text, int at, Added[] candidates)
    {
        foreach (var token in candidates)
        {
            if (string.CompareOrdinal(text, at, token.Content, 0, token.Content.Length) != 0 ||
                at + token.Content.Length > text.Length)
                continue;
            if (token.SingleWord && ((at > 0 && IsWordChar(text[at - 1])) || (at + token.Content.Length < text.Length &&
                                                                              IsWordChar(
                                                                                  text[at + token.Content.Length]))))
                continue;
            return token;
        }

        return null;
    }

    private static bool IsWordChar(char c)
    {
        return char.IsLetterOrDigit(c) || c == '_';
    }

    // a character the vocabulary lacks becomes its bytes or the unknown token, then the merges run
    private int[] Word(string word)
    {
        if (word.Length == 0)
            return [];
        if (_ignoreMerges && _vocab.TryGetValue(word, out var whole))
            return [whole];
        if (word.Length <= CachedWordLength && _cache.TryGetValue(word, out var cached))
            return cached;
        var symbols = new List<int>(word.Length);
        var lastUnknown = false;
        foreach (var rune in word.EnumerateRunes())
        {
            var s = rune.ToString();
            if (_vocab.TryGetValue(s, out var id))
            {
                symbols.Add(id);
                lastUnknown = false;
                continue;
            }

            if (_byteFallback && Bytes(s) is { } bytes)
            {
                symbols.AddRange(bytes);
                lastUnknown = false;
                continue;
            }

            if (_unknown is { } unk && !(lastUnknown && _fuseUnknown))
                symbols.Add(unk);
            lastUnknown = _unknown is not null;
        }

        var ids = Merge(symbols);
        if (word.Length <= CachedWordLength && _cache.Count < CacheLimit)
            _cache.TryAdd(word, ids);
        return ids;
    }

    private int[]? Bytes(string s)
    {
        var utf8 = Encoding.UTF8.GetBytes(s);
        var ids = new int[utf8.Length];
        for (var i = 0; i < utf8.Length; i++)
        {
            if (!_vocab.TryGetValue(string.Create(CultureInfo.InvariantCulture, $"<0x{utf8[i]:X2}>"), out var id))
                return null;
            ids[i] = id;
        }

        return ids;
    }

    // lowest merge rank first, the leftmost of equal ranks
    private int[] Merge(List<int> symbols)
    {
        var n = symbols.Count;
        if (n < 2)
            return [.. symbols];
        var id = symbols.ToArray();
        var next = new int[n];
        var prev = new int[n];
        var alive = new bool[n];
        var queue = new PriorityQueue<(int At, int Left, int Right, int Joined), (int Rank, int At)>();
        for (var i = 0; i < n; i++)
        {
            (prev[i], next[i], alive[i]) = (i - 1, i + 1 < n ? i + 1 : -1, true);
            if (i + 1 < n && _merges.TryGetValue(Key(id[i], id[i + 1]), out var m))
                queue.Enqueue((i, id[i], id[i + 1], m.Id), (m.Rank, i));
        }

        while (queue.TryDequeue(out var top, out _))
        {
            var (at, left, right, joined) = top;
            var after = alive[at] ? next[at] : -1;
            if (after < 0 || id[at] != left || id[after] != right)
                continue; // one of the two has been merged away since
            id[at] = joined;
            alive[after] = false;
            next[at] = next[after];
            if (next[at] >= 0)
                prev[next[at]] = at;
            if (prev[at] >= 0 && _merges.TryGetValue(Key(id[prev[at]], joined), out var before))
                queue.Enqueue((prev[at], id[prev[at]], joined, before.Id), (before.Rank, prev[at]));
            if (next[at] >= 0 && _merges.TryGetValue(Key(joined, id[next[at]]), out var behind))
                queue.Enqueue((at, joined, id[next[at]], behind.Id), (behind.Rank, at));
        }

        var result = new List<int>(n);
        for (var i = 0; i >= 0; i = next[i])
            result.Add(id[i]);
        return [.. result];
    }

    private static long Key(int left, int right)
    {
        return ((long)left << 32) | (uint)right;
    }

    private static string? Text(JsonElement e, string name)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) &&
               v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
    }

    private static bool Flag(JsonElement e, string name)
    {
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    }

    private static bool None(JsonElement e)
    {
        return e.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null;
    }

    private static Regex Pattern(JsonElement pattern)
    {
        return pattern.TryGetProperty("String", out var s)
            ? new Regex(Regex.Escape(s.GetString()!),
                RegexOptions.CultureInvariant | RegexOptions.Compiled)
            : pattern.TryGetProperty("Regex", out var r)
                ? new Regex(r.GetString()!, RegexOptions.CultureInvariant | RegexOptions.Compiled)
                : throw new NotSupportedException(
                    "a pattern that is neither a string nor a regular expression is not read");
    }

    private static Func<string, string> Normalizer(JsonElement e)
    {
        if (None(e))
            return s => s;
        switch (Text(e, "type"))
        {
            case "Sequence":
                var steps = e.GetProperty("normalizers").EnumerateArray().Select(Normalizer).ToArray();
                return s => steps.Aggregate(s, (text, step) => step(text));
            case "Replace":
                var pattern = Pattern(e.GetProperty("pattern"));
                // the replacement is text, not a substitution pattern
                var content = e.GetProperty("content").GetString()!;
                return s => pattern.Replace(s, _ => content);
            case "NFC": return s => s.Normalize(NormalizationForm.FormC);
            case "NFD": return s => s.Normalize(NormalizationForm.FormD);
            case "NFKC": return s => s.Normalize(NormalizationForm.FormKC);
            case "NFKD": return s => s.Normalize(NormalizationForm.FormKD);
            case var other: throw new NotSupportedException($"the normalizer '{other}' is not read");
        }
    }

    private static Func<List<string>, List<string>> PreTokenizer(JsonElement e)
    {
        if (None(e))
            return words => words;
        switch (Text(e, "type"))
        {
            case "Sequence":
                var steps = e.GetProperty("pretokenizers").EnumerateArray().Select(PreTokenizer).ToArray();
                return words => steps.Aggregate(words, (w, step) => step(w));
            case "Split":
                var pattern = Pattern(e.GetProperty("pattern"));
                var behaviour = Text(e, "behavior") ?? "Removed";
                if (behaviour is not ("Isolated" or "Removed" or "MergedWithPrevious" or "MergedWithNext"))
                    throw new NotSupportedException($"the split behaviour '{behaviour}' is not read");
                var invert = Flag(e, "invert");
                return words => [.. words.SelectMany(w => Split(w, pattern, behaviour, invert))];
            case "ByteLevel":
                var prefixSpace = Flag(e, "add_prefix_space");
                var words2 = e.TryGetProperty("use_regex", out var use) && use.ValueKind == JsonValueKind.False
                    ? null
                    : ByteLevelWords;
                return words =>
                [
                    .. words.SelectMany(w =>
                    {
                        var text = prefixSpace && w.Length > 0 && !char.IsWhiteSpace(w[0]) ? " " + w : w;
                        return (words2 is null ? [text] : words2.Matches(text).Select(m => m.Value)).Select(ByteChars);
                    })
                ];
            case var other: throw new NotSupportedException($"the pre-tokenizer '{other}' is not read");
        }
    }

    // with invert the matches are the pieces and the text between them the delimiters
    internal static IEnumerable<string> Split(string text, Regex pattern, string behaviour, bool invert)
    {
        var spans = new List<(int Start, int End, bool Delimiter)>();
        var at = 0;
        foreach (Match m in pattern.Matches(text))
        {
            if (m.Length == 0)
                continue;
            if (m.Index > at)
                spans.Add((at, m.Index, invert));
            spans.Add((m.Index, m.Index + m.Length, !invert));
            at = m.Index + m.Length;
        }

        if (at < text.Length)
            spans.Add((at, text.Length, invert));

        var pieces = new List<(int Start, int End)>();
        var previousDelimiter = false;
        var joinNext = false;
        foreach (var (start, end, delimiter) in spans)
        {
            switch (behaviour)
            {
                case "Removed" when delimiter:
                    break;
                case "MergedWithPrevious" when delimiter && !previousDelimiter && pieces.Count > 0:
                    pieces[^1] = (pieces[^1].Start, end);
                    break;
                case "MergedWithNext" when joinNext && pieces.Count > 0:
                    pieces[^1] = (pieces[^1].Start, end);
                    break;
                default:
                    pieces.Add((start, end));
                    break;
            }

            // a delimiter takes the piece after it; a run of delimiters stays one piece each
            joinNext = behaviour == "MergedWithNext" && delimiter;
            previousDelimiter = delimiter;
        }

        return pieces.Where(p => p.End > p.Start).Select(p => text[p.Start..p.End]);
    }

    // GPT-2 byte-level alphabet: a printable byte is its own character, every other byte one from 256 up
    private static char[] ByteTable()
    {
        var table = new char[256];
        var spare = 256;
        for (var b = 0; b < 256; b++)
            table[b] = b is >= '!' and <= '~' or >= 0xA1 and <= 0xAC or >= 0xAE and <= 0xFF ? (char)b : (char)spare++;
        return table;
    }

    private static string ByteChars(string text)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        return string.Create(utf8.Length, utf8, static (span, bytes) =>
        {
            for (var i = 0; i < bytes.Length; i++)
                span[i] = ByteToChar[bytes[i]];
        });
    }

    private static (long[] Before, long[] After) Template(JsonElement e)
    {
        if (None(e))
            return ([], []);
        switch (Text(e, "type"))
        {
            case "Sequence":
                var parts = e.GetProperty("processors").EnumerateArray().Where(p => Text(p, "type") != "ByteLevel")
                    .ToList();
                return parts.Count switch
                {
                    0 => ([], []),
                    1 => Template(parts[0]),
                    _ => throw new NotSupportedException("more than one template in the post-processor is not read")
                };
            case "ByteLevel":
                return ([], []);
            case "TemplateProcessing":
                var special = e.GetProperty("special_tokens");
                var before = new List<long>();
                var after = new List<long>();
                var seen = false;
                foreach (var item in e.GetProperty("single").EnumerateArray())
                {
                    if (item.TryGetProperty("Sequence", out _))
                    {
                        seen = true;
                        continue;
                    }

                    var name = item.GetProperty("SpecialToken").GetProperty("id").GetString()!;
                    (seen ? after : before).AddRange(special.GetProperty(name).GetProperty("ids").EnumerateArray()
                        .Select(i => i.GetInt64()));
                }

                return ([.. before], [.. after]);
            case var other: throw new NotSupportedException($"the post-processor '{other}' is not read");
        }
    }

    private static long Padding(JsonElement root, string path, Dictionary<string, int> vocab)
    {
        if (root.TryGetProperty("padding", out var padding) && padding.ValueKind == JsonValueKind.Object &&
            padding.TryGetProperty("pad_id", out var id))
            return id.GetInt64();
        var config = Path.Combine(Path.GetDirectoryName(path)!, "tokenizer_config.json");
        if (!File.Exists(config))
            return 0;
        using var doc = JsonDocument.Parse(File.ReadAllBytes(config));
        if (!doc.RootElement.TryGetProperty("pad_token", out var pad))
            return 0;
        var token = pad.ValueKind == JsonValueKind.String ? pad.GetString() : Text(pad, "content");
        return token is not null && vocab.TryGetValue(token, out var padId) ? padId : 0;
    }

    private sealed record Added(string Content, int Id, bool SingleWord, bool LeftStrip, bool RightStrip);
}