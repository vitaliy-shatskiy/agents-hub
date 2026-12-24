using System.Text.RegularExpressions;

namespace AgentsHub.Memory.Import;

/// <summary>The configured work terms (<c>Memory:WorkTerms</c>, term to organisation).</summary>
/// <remarks>
/// Case-insensitive at word boundaries, where a camel-case hump, a digit or punctuation is a boundary. The earliest match wins, then
/// the longer term. A search out of time counts as matched (fail closed).
/// </remarks>
public sealed class WorkTermMatcher : IWorkTermMatcher
{
    private readonly (string Term, string Org, Regex Pattern)[] _terms;

    public WorkTermMatcher(IReadOnlyDictionary<string, string> termToOrg, TimeSpan? matchTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(termToOrg);
        _terms =
        [
            .. termToOrg.Where(t => !string.IsNullOrWhiteSpace(t.Key))
                .OrderByDescending(t => t.Key.Length).ThenBy(t => t.Key, StringComparer.Ordinal)
                .Select(t => (t.Key, t.Value, new Regex(
                    string.Join(@"\s+",
                        t.Key.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape)),
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeout ?? TimeSpan.FromSeconds(1))))
        ];
    }

    public static WorkTermMatcher None { get; } = new(new Dictionary<string, string>());

    public bool Loaded => _terms.Length > 0;

    public bool LoadFailed => false;

    public string? MatchedOrg(string text)
    {
        return Match(text)?.Org;
    }

    public WorkTermHit? Match(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string? org = null;
        var at = int.MaxValue;
        var timedOut = false;
        foreach (var (_, o, pattern) in _terms)
        {
            int index;
            try
            {
                index = FirstAt(pattern, text);
            }
            catch (RegexMatchTimeoutException)
            {
                // not knowing is not "personal": the term counts as found at the text's start
                (index, timedOut) = (0, true);
            }

            if (index >= 0 && index < at)
                (org, at) = (o, index);
        }

        return org is null ? null : new WorkTermHit(org, timedOut);
    }

    /// <summary>-1 when nowhere.</summary>
    private static int FirstAt(Regex pattern, string text)
    {
        for (var m = pattern.Match(text); m.Success; m = pattern.Match(text, m.Index + 1))
            if (IsBoundary(text, m.Index) && IsBoundary(text, m.Index + m.Length))
                return m.Index;
        return -1;
    }

    /// <summary>True when a word may start or end between <c>text[at - 1]</c> and <c>text[at]</c>.</summary>
    private static bool IsBoundary(string text, int at)
    {
        if (at <= 0 || at >= text.Length)
            return true;
        var (before, after) = (text[at - 1], text[at]);
        if (!char.IsLetter(before) || !char.IsLetter(after))
            return true;
        if (char.IsLower(before) && char.IsUpper(after))
            return true; // acmeClient
        return char.IsUpper(before) && char.IsUpper(after) && at + 1 < text.Length &&
               char.IsLower(text[at + 1]); // ACMEClient
    }
}