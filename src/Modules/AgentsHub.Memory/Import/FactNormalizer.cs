using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AgentsHub.Memory.Import;

/// <summary>"Equal after normalisation" (D96), for comparing and hashing only: stored text is never changed.</summary>
/// <remarks>
/// Prose ignores case, whitespace runs, a leading bullet and trailing <c>.;:</c>; a leading number stays. Code spans, tables and
/// fenced blocks are compared as written.
/// </remarks>
public static partial class FactNormalizer
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^[-*+]\s+")]
    private static partial Regex ListMarker();

    [GeneratedRegex(@"(?<!`)(`+)(?!`).+?(?<!`)\1(?!`)", RegexOptions.Singleline)]
    private static partial Regex CodeSpan();

    [GeneratedRegex(@"^[ \t]*(```|~~~)", RegexOptions.Multiline)]
    private static partial Regex Fence();

    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var s = text.Normalize(NormalizationForm.FormC);
        var folded = new StringBuilder(s.Length);
        var at = 0;
        foreach (Match span in CodeSpan().Matches(s))
        {
            folded.Append(Prose(s[at..span.Index])).Append(span.Value);
            at = span.Index + span.Length;
        }

        folded.Append(Prose(s[at..]));
        var result = ListMarker().Replace(folded.ToString().Trim(), "");
        return result.TrimEnd('.', ';', ':', ' ');
    }

    // upper case is the invariant fold .NET recommends (CA1308); equality is all that matters here
    private static string Prose(string text)
    {
        return Whitespace().Replace(text, " ").ToUpperInvariant();
    }

    public static bool IsExact(string text)
    {
        return Fence().IsMatch(text);
    }

    /// <summary>SHA-256 over the normalised text, why and how.</summary>
    /// <param name="exact">A table or code block, hashed as written; text with a fenced block is exact regardless.</param>
    public static string Hash(string text, string? why, string? how, bool exact = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        var body = exact || IsExact(text)
            ? "\u0001exact\n" + text.Normalize(NormalizationForm.FormC).ReplaceLineEndings("\n")
            : Normalize(text);
        return Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(body + "\n" + Normalize(why ?? "") + "\n" + Normalize(how ?? ""))));
    }
}