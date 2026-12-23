using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph;

namespace AgentsHub.Search;

/// <summary>A summary's words, cached by <see cref="SessionWords"/> while its row's revision is unchanged.</summary>
public sealed record SessionDoc(
    long AttrId,
    long Revision,
    string Text,
    DateTimeOffset ChangedAt,
    IReadOnlyDictionary<string, int> Counts,
    int Length);

public sealed record SessionHit(SessionText Session, string Snippet, DateTimeOffset ChangedAt, double Score);

/// <summary>
/// In-process BM25 over session summaries: words upper-cased and lightly stemmed, ids kept whole, common and question words dropped.
/// </summary>
/// <remarks>A query of one or two words needs all of them, a longer one at least half.</remarks>
public static partial class SessionRanking
{
    private const double K1 = 1.2;
    private const double B = 0.75;
    private const int SnippetChars = 300;

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "and", "or", "not", "no", "of", "to", "in", "on", "at", "by", "for", "from", "with", "about",
        "into", "as", "is",
        "are", "was", "were", "be", "been", "being", "it", "its", "this", "that", "these", "those", "there", "then",
        "than", "so", "do",
        "does", "did", "done", "doing", "we", "i", "you", "he", "she", "they", "our", "my", "your", "us", "me", "what",
        "why", "how", "when",
        "where", "which", "who", "whom", "whose", "has", "have", "had", "can", "could", "should", "would", "will",
        "shall", "may", "might",
        "must", "last", "week", "past", "ago", "any", "some", "all", "get", "got"
    };

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:-\p{N}+)?")]
    private static partial Regex Word();

    /// <summary>Each word once, in query order.</summary>
    public static IReadOnlyList<string> Terms(string text)
    {
        return [.. Words(text).Where(w => !Stop.Contains(w)).Distinct(StringComparer.Ordinal)];
    }

    private static IEnumerable<string> Words(string text)
    {
        return Word().Matches(text).Select(m => Stem(m.Value.ToUpperInvariant()));
    }

    /// <summary>A light suffix strip, never below four letters; a word with a digit is kept as is.</summary>
    private static string Stem(string w)
    {
        if (w.Any(char.IsDigit))
            return w;
        foreach (var suffix in (ReadOnlySpan<string>)["ing", "ied", "ies", "ed", "es", "s"])
        {
            if (!w.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || w.Length - suffix.Length < 4)
                continue;
            var stem = w[..^suffix.Length];
            return suffix switch
            {
                "ied" or "ies" => stem + "Y",
                // "es" only after s, x, z, ch, sh (switches, boxes); "drives" is "drive" + s
                "es" => stem.EndsWith('S', StringComparison.Ordinal) || stem.EndsWith('X', StringComparison.Ordinal) || stem.EndsWith('Z', StringComparison.Ordinal) ||
                        stem.EndsWith("CH", StringComparison.Ordinal)
                        || stem.EndsWith("SH", StringComparison.Ordinal)
                    ? stem
                    : w[..^1],
                "s" => w.EndsWith("SS", StringComparison.Ordinal) ? w : stem,
                _ => stem
            };
        }

        return w;
    }

    /// <summary>Best first (score, then newer, then key). <paramref name="matched"/> counts all matches, not only the returned ones.</summary>
    public static IReadOnlyList<SessionHit> Rank(string query, IReadOnlyList<SessionText> sessions, int limit,
        out int matched,
        SessionWords? cache = null)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        matched = 0;
        var terms = Terms(query);
        if (terms.Count == 0 || sessions.Count == 0)
            return [];
        var need = terms.Count <= 2 ? terms.Count : (terms.Count + 1) / 2;
        var docs = cache is null ? [.. sessions.Select(Read)] : cache.Of(sessions);
        var avg = docs.Average(d => (double)Math.Max(1, d.Length));
        var df = terms.ToDictionary(t => t, t => docs.Count(d => d.Counts.ContainsKey(t)), StringComparer.Ordinal);
        var scored = new List<(int Index, double Score)>();
        for (var i = 0; i < docs.Count; i++)
        {
            var d = docs[i];
            var present = terms.Where(d.Counts.ContainsKey).ToList();
            if (present.Count < need)
                continue;
            var score = 0.0;
            foreach (var t in present)
            {
                var idf = Math.Log(1 + (docs.Count - df[t] + 0.5) / (df[t] + 0.5));
                var tf = d.Counts[t];
                score += idf * (tf * (K1 + 1)) / (tf + K1 * (1 - B + B * d.Length / avg));
            }

            scored.Add((i, score));
        }

        matched = scored.Count;
        // the snippet, the costly part, only for what is returned
        return
        [
            .. scored.OrderByDescending(s => s.Score).ThenByDescending(s => docs[s.Index].ChangedAt)
                .ThenBy(s => sessions[s.Index].Ref.Key, StringComparer.Ordinal).Take(limit)
                .Select(s => new SessionHit(sessions[s.Index], Snippet(docs[s.Index].Text, terms),
                    docs[s.Index].ChangedAt, s.Score))
        ];
    }

    internal static SessionDoc Read(SessionText s)
    {
        string text = "", title = "", heading = "";
        var at = DateTimeOffset.MinValue;
        try
        {
            using var json = JsonDocument.Parse(s.Json ?? "null");
            var root = json.RootElement;
            text = Str(root, "text");
            title = Str(root, "title");
            heading = Str(root, "heading");
            if (DateTimeOffset.TryParseExact(Str(root, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var d))
                at = d;
        }
        catch (JsonException)
        {
            // a row no parser of this version wrote: searched by its label alone
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var length = 0;
        foreach (var w in Words($"{title}\n{heading}\n{text}\n{s.Label}"))
        {
            counts[w] = counts.GetValueOrDefault(w) + 1;
            length++;
        }

        return new SessionDoc(s.AttrId, s.Revision, text, at, counts, length);
    }

    private static string Str(JsonElement e, string name)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) &&
               v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";
    }

    /// <summary>The line holding the most query words (the first of equals), cut around its first one.</summary>
    private static string Snippet(string text, IReadOnlyList<string> terms)
    {
        var best = "";
        var most = -1;
        foreach (var line in text.Split('\n'))
        {
            var n = Words(line).Where(terms.Contains).Distinct(StringComparer.Ordinal).Count();
            if (n > most)
                (best, most) = (line, n);
        }

        best = string.Join(' ', best.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (best.Length <= SnippetChars)
            return best;
        var first = Word().Matches(best).FirstOrDefault(m => terms.Contains(Stem(m.Value.ToUpperInvariant())))?.Index ??
                    0;
        var start = Math.Max(0, Math.Min(first - SnippetChars / 4, best.Length - SnippetChars));
        return string.Concat(start > 0 ? "..." : "", best.AsSpan(start, SnippetChars),
            start + SnippetChars < best.Length ? "..." : "");
    }
}

/// <summary>A thread-safe cache of summary words by attribute row id, valid while the row's revision is the same.</summary>
/// <remarks>
/// Entries unread for <see cref="KeepCalls"/> calls are dropped once the cache is large, so alternating scopes evict nothing.
/// </remarks>
public sealed class SessionWords
{
    public const int KeepCalls = 64;

    private readonly ConcurrentDictionary<long, (SessionDoc Doc, long Seen)> _docs = new();
    private long _calls;
    private int _largest;

    public int Count => _docs.Count;

    /// <summary>Attribute row id to revision: the graph read may skip the JSON of these rows.</summary>
    public IReadOnlyDictionary<long, long> Known => _docs.ToDictionary(e => e.Key, e => e.Value.Doc.Revision);

    /// <summary>In order of <paramref name="sessions"/>; a row read without JSON comes from the cache, or by label only if evicted meanwhile.</summary>
    public IReadOnlyList<SessionDoc> Of(IReadOnlyList<SessionText> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        var call = Interlocked.Increment(ref _calls);
        var largest = Math.Max(Volatile.Read(ref _largest), sessions.Count);
        Volatile.Write(ref _largest, largest);
        var docs = new List<SessionDoc>(sessions.Count);
        foreach (var s in sessions)
        {
            SessionDoc d;
            if (s.Json is not null)
            {
                d = SessionRanking.Read(s);
            }
            else if (_docs.TryGetValue(s.AttrId, out var held) && held.Doc.Revision == s.Revision)
            {
                d = held.Doc;
            }
            else
            {
                docs.Add(SessionRanking
                    .Read(s));
                continue;
            }

            _docs[s.AttrId] = (d, call);
            docs.Add(d);
        }

        if (_docs.Count > 2 * largest + 64)
            foreach (var old in _docs.Where(e => e.Value.Seen < call - KeepCalls).Select(e => e.Key).ToList())
                _docs.TryRemove(old, out _);
        return docs;
    }
}