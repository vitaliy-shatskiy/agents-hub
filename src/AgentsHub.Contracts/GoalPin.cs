using System.Globalization;
using System.Text;

namespace AgentsHub.Contracts;

/// <summary>
///     The session goal pin, shared by the hooks, which pick the goal out of a prompt and print it, and the hub, which
///     keeps it per session and says when it is due: the session's first prompt or its latest <c>/goal</c>, as one line
///     of at most <see cref="MaxChars" /> characters, printed again on every tenth prompt and after a compaction or resume.
/// </summary>
public static class GoalPin
{
    /// <summary>The most of a goal that is kept.</summary>
    public const int MaxChars = 300;

    private const string Prefix = "goal: ";

    private const string Ellipsis = "…";

    /// <summary>Text read past <see cref="MaxChars" />, to tell a cut from a fit and to find the last whole text element.</summary>
    private const int Slack = 16;

    /// <summary>The sources of a session start (the event's <c>source</c>) that print the goal again: the context was rebuilt.</summary>
    public static bool Reprints(string? source)
    {
        return source is "compact" or "resume";
    }

    /// <summary>The line that prints <paramref name="goal" />, without a line end.</summary>
    public static string Line(string goal)
    {
        return Prefix + goal;
    }

    /// <summary>
    ///     <paramref name="text" /> as a goal: one trimmed line with whitespace and control runs collapsed, at most
    ///     <see cref="MaxChars" /> characters. A longer one is cut between text elements and ends in <c>…</c>; may be empty.
    /// </summary>
    public static string OneLine(ReadOnlySpan<char> text)
    {
        var s = new StringBuilder(Math.Min(text.Length, MaxChars + Slack));
        var gap = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                gap = s.Length > 0;
                continue;
            }

            if (s.Length + (gap ? 1 : 0) >= MaxChars + Slack)
                break;
            if (gap)
                s.Append(' ');
            gap = false;
            s.Append(c);
        }

        return Cut(s.ToString(), MaxChars);
    }

    /// <summary>At most <paramref name="at" /> characters, the last one <c>…</c> when cut; cut between text elements.</summary>
    private static string Cut(string s, int at)
    {
        if (s.Length <= at)
            return s;
        var keep = 0;
        var e = StringInfo.GetTextElementEnumerator(s);
        while (e.MoveNext() && e.ElementIndex + ((string)e.Current).Length <= at - Ellipsis.Length)
            keep = e.ElementIndex + ((string)e.Current).Length;
        return string.Concat(s.AsSpan(0, keep), Ellipsis);
    }
}