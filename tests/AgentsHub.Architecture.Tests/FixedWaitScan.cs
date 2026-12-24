using System.Globalization;

namespace AgentsHub.Architecture.Tests;

/// <summary>
/// Finds fixed short waits in a test source: a <c>TimeSpan</c> literal, a millisecond literal or a <c>static readonly TimeSpan</c> field under <see cref="TestTimeoutsHang" /> passed to a wait call.
/// <c>Task.Delay</c> on a <c>TimeProvider</c> is skipped only in its three-argument form: the two-argument one reads like the cancellation-token overload to a text scan.
/// </summary>
internal static class FixedWaitScan
{
    public static readonly TimeSpan TestTimeoutsHang = TestTimeouts.Hang;

    /// <summary>
    ///     The scanned calls, whether the call also takes its wait as an integer of milliseconds, and the argument count that
    ///     means the call runs on a TimeProvider (0: none does).
    /// </summary>
    private static readonly (string Text, bool Milliseconds, int ClockArgs)[] Calls =
    [
        (".WaitAsync(", false, 0), ("Poll.UntilAsync(", false, 0), (".CancelAfter(", true, 0), ("Task.Delay(", true, 3),
        ("new CancellationTokenSource(", true, 0)
    ];

    private static readonly (string Prefix, double Seconds)[] Units =
        [("TimeSpan.FromMilliseconds(", 0.001), ("TimeSpan.FromSeconds(", 1), ("TimeSpan.FromMinutes(", 60)];

    private const string FieldDeclaration = "static readonly TimeSpan ";

    public sealed record Finding(int Line, string Text);

    public static IReadOnlyList<Finding> Find(string source, IReadOnlySet<string> shortFields)
    {
        ArgumentNullException.ThrowIfNull(source);
        var found = new List<Finding>();
        foreach (var (call, milliseconds, clockArgs) in Calls)
            for (var at = source.IndexOf(call, StringComparison.Ordinal); at >= 0;
                 at = source.IndexOf(call, at + call.Length, StringComparison.Ordinal))
            {
                var open = at + call.Length;
                if (Close(source, open) is not { } close)
                    break;
                var args = TopLevelArgs(source[open..close]);
                if (clockArgs > 0 && args.Count == clockArgs)
                    continue;
                if (args.Select(a => a.Trim()).Any(a =>
                        IsShortLiteral(a) || shortFields.Contains(a) || (milliseconds && IsShortMilliseconds(a))))
                    found.Add(new Finding(LineOf(source, at), LineText(source, at)));
            }

        return [.. found.OrderBy(f => f.Line)];
    }

    public static IReadOnlyList<string> ShortFields(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var fields = new List<string>();
        for (var at = source.IndexOf(FieldDeclaration, StringComparison.Ordinal); at >= 0;
             at = source.IndexOf(FieldDeclaration, at + 1, StringComparison.Ordinal))
        {
            var rest = source[(at + FieldDeclaration.Length)..];
            var eq = rest.IndexOf('=', StringComparison.Ordinal);
            var end = rest.IndexOf(';', StringComparison.Ordinal);
            if (eq > 0 && end > eq && IsShortLiteral(rest[(eq + 1)..end]))
                fields.Add(rest[..eq].Trim());
        }

        return fields;
    }

    private static bool IsShortLiteral(string argument)
    {
        var t = argument.Trim();
        foreach (var (prefix, seconds) in Units)
            if (t.StartsWith(prefix, StringComparison.Ordinal) && t.EndsWith(')')
                                                              && double.TryParse(
                                                                  t[prefix.Length..^1].Replace("_", "",
                                                                      StringComparison.Ordinal), NumberStyles.Float,
                                                                  CultureInfo.InvariantCulture, out var n))
                return TimeSpan.FromSeconds(n * seconds) < TestTimeoutsHang;
        return false;
    }

    private static bool IsShortMilliseconds(string argument)
    {
        return long.TryParse(argument.Replace("_", "", StringComparison.Ordinal), NumberStyles.None,
                   CultureInfo.InvariantCulture, out var ms)
               && TimeSpan.FromMilliseconds(ms) < TestTimeoutsHang;
    }

    private static int? Close(string s, int open)
    {
        var depth = 1;
        var i = open;
        while (i < s.Length)
        {
            switch (s[i])
            {
                case '"':
                    i = StringEnd(s, i);
                    break;
                case '(':
                    depth++;
                    break;
                case ')' when --depth == 0:
                    return i;
            }

            i++;
        }

        return null;
    }

    private static List<string> TopLevelArgs(string args)
    {
        var parts = new List<string>();
        int depth = 0, start = 0, i = 0;
        while (i < args.Length)
        {
            switch (args[i])
            {
                case '"':
                    i = StringEnd(args, i);
                    break;
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}':
                    depth--;
                    break;
                case ',' when depth == 0:
                    parts.Add(args[start..i]);
                    start = i + 1;
                    break;
            }

            i++;
        }

        parts.Add(args[start..]);
        return parts;
    }

    private static int StringEnd(string s, int quote)
    {
        var verbatim = quote > 0 && s[quote - 1] == '@';
        var i = quote + 1;
        while (i < s.Length && s[i] != '"')
            i += !verbatim && s[i] == '\\' ? 2 : 1;
        return i;
    }

    private static int LineOf(string s, int at)
    {
        return s.AsSpan(0, at).Count('\n') + 1;
    }

    private static string LineText(string s, int at)
    {
        var start = s.LastIndexOf('\n', Math.Max(at - 1, 0)) + 1;
        var end = s.IndexOf('\n', at);
        return s[start..(end < 0 ? s.Length : end)].Trim();
    }
}
