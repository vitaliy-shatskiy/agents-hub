using System.Text.RegularExpressions;

namespace AgentsHub.Graph.Indexing;

/// <summary>
/// The terms of a fact that rank a cited file's diff (D145, D187): identifiers, paths, file names and quoted
/// phrases; never plain words or bare numbers.
/// </summary>
public static partial class FactTerms
{
    /// <summary>The shortest term kept: two characters match too much of a diff.</summary>
    public const int MinLength = 3;

    [GeneratedRegex(@"(?:\b[A-Za-z]:(?=[\\/]))?[\p{L}\p{N}_.\-/\\]+")]
    private static partial Regex Token();

    [GeneratedRegex("`([^`\\r\\n]+)`|\"([^\"\\r\\n]+)\"|“([^“”\\r\\n]+)”")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"^[\p{N}.\-_/\\:,\s]+\z")]
    private static partial Regex BareNumber();

    [GeneratedRegex(@"[\p{L}\p{N}][.\-][\p{L}\p{N}]")]
    private static partial Regex InnerDotOrDash();

    [GeneratedRegex(@"\p{L}\p{N}|\p{N}\p{L}")]
    private static partial Regex DigitBesideLetter();

    /// <summary>Terms of the fact, at most SourceHistoryLimits.MaxTerms, longest first.</summary>
    public static IReadOnlyList<string> From(string text, string? why, string? howToApply)
    {
        ArgumentNullException.ThrowIfNull(text);
        var found = new List<string>();
        foreach (var part in new[] { text, why, howToApply })
        {
            if (string.IsNullOrEmpty(part))
                continue;
            foreach (Match q in Quoted().Matches(part))
            {
                var phrase = Collapse(q.Groups[1].Success ? q.Groups[1].Value :
                    q.Groups[2].Success ? q.Groups[2].Value : q.Groups[3].Value);
                var words = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                if (words is >= 1 and <= 5)
                    found.Add(phrase);
            }

            foreach (Match m in Token().Matches(part))
            {
                var token = m.Value.TrimEnd('.', '-').TrimStart('-');
                if (IsPath(token))
                {
                    found.Add(token);
                    found.Add(FileName(token));
                }
                else if (IsIdentifier(token))
                {
                    found.Add(token);
                }
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        return found
            .Where(t => t.Length >= MinLength && !BareNumber().IsMatch(t))
            .Where(t => seen.Add(IsName(t) ? t : t.ToUpperInvariant()))
            .Select((t, i) => (t, i))
            .OrderByDescending(x => x.t.Length).ThenBy(x => x.i)
            .Take(SourceHistoryLimits.MaxTerms)
            .Select(x => x.t)
            .ToList();
    }

    /// <summary>A name is matched by exact spelling; a quoted word or phrase ignoring case.</summary>
    public static bool IsName(string term)
    {
        ArgumentNullException.ThrowIfNull(term);
        return !term.Contains(' ', StringComparison.Ordinal) && (IsPath(term) || IsIdentifier(term));
    }

    private static bool IsPath(string token)
    {
        return (token.Contains('/', StringComparison.Ordinal) || token.Contains('\\', StringComparison.Ordinal)) &&
               !BareNumber().IsMatch(token);
    }

    private static bool IsIdentifier(string token)
    {
        if (token.Length == 0 || BareNumber().IsMatch(token))
            return false;
        var innerCapital = token.Skip(1).Any(char.IsUpper) && token.Any(char.IsLower);
        return innerCapital || token.Contains('_', StringComparison.Ordinal) || InnerDotOrDash().IsMatch(token) ||
               DigitBesideLetter().IsMatch(token);
    }

    private static string FileName(string path)
    {
        var cut = path.TrimEnd('/', '\\');
        var at = cut.LastIndexOfAny(['/', '\\']);
        return at < 0 ? cut : cut[(at + 1)..];
    }

    private static string Collapse(string phrase)
    {
        return string.Join(' ', phrase.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}