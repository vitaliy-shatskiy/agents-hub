using System.Buffers;
using System.Globalization;
using System.Text;

namespace AgentsHub.Formats;

/// <summary>
///     A TOON encoder for the shapes the hub prints (spec v4.1, https://github.com/toon-format/spec): two-space
///     indentation, comma delimiter. Every line ends with <c>\n</c> except the single line of <see cref="Line" />.
/// </summary>
public static class Toon
{
    private const string Indent = "  ";

    private static readonly SearchValues<char> Special =
        SearchValues.Create(":\"\\[]{}," + string.Concat(Enumerable.Range(0, 0x20).Select(c => (char)c)));

    private static readonly SearchValues<char> KeyTail =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_.");

    /// <summary>
    ///     A primitive: <c>null</c>; <c>true</c>/<c>false</c>; a number in canonical decimal form (non-finite = <c>null</c>);
    ///     an instant as <c>yyyy-MM-ddTHH:mmZ</c> UTC; any other value as its invariant text, quoted when spec 7.2 requires
    ///     it.
    /// </summary>
    public static string Scalar(object? v)
    {
        return v switch
        {
            null => "null",
            bool b => b ? "true" : "false",
            string s => Text(s),
            DateTimeOffset t => Text(t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture)),
            decimal d => Canonical(d),
            double d => Number(d, d.ToString("R", CultureInfo.InvariantCulture)),
            float f => Number(f, f.ToString("R", CultureInfo.InvariantCulture)),
            sbyte or byte or short or ushort or int or uint or long or ulong => ((IFormattable)v).ToString(null,
                CultureInfo.InvariantCulture),
            IFormattable x => Text(x.ToString(null, CultureInfo.InvariantCulture)),
            _ => Text(v.ToString() ?? "")
        };
    }

    /// <summary><c>name:</c> followed by one indented <c>key: value</c> line per pair.</summary>
    public static string Fields(string name, IReadOnlyList<(string Key, object? Value)> kv)
    {
        var s = new StringBuilder().Append(Key(name)).Append(":\n");
        foreach (var (k, v) in kv)
            s.Append(Indent).Append(Key(k)).Append(": ").Append(Scalar(v)).Append('\n');
        return s.ToString();
    }

    /// <summary>A tabular array: <c>name[N]{f1,f2}:</c> followed by one indented row line per row.</summary>
    /// <exception cref="ArgumentException">A row's length differs from the field count.</exception>
    public static string Table(string name, IReadOnlyList<string> fields, IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        var s = new StringBuilder().Append(Key(name)).Append('[')
            .Append(rows.Count.ToString(CultureInfo.InvariantCulture)).Append("]{")
            .AppendJoin(',', fields.Select(Key)).Append("}:\n");
        foreach (var row in rows)
        {
            if (row.Count != fields.Count)
                throw new ArgumentException($"a {name} row has {row.Count} cells for {fields.Count} fields",
                    nameof(rows));
            s.Append(Indent).AppendJoin(',', row.Select(Scalar)).Append('\n');
        }

        return s.ToString();
    }

    /// <summary><c>key: value</c>, without a line end.</summary>
    public static string Line(string key, object? value)
    {
        return Key(key) + ": " + Scalar(value);
    }

    /// <summary>Spec 7.3: a key matching <c>^[A-Za-z_][A-Za-z0-9_.]*$</c> stays bare, any other is quoted.</summary>
    private static string Key(string key)
    {
        return IsBareKey(key) ? key : Quote(key);
    }

    /// <summary>Spec 7.2 for a value under the comma delimiter.</summary>
    private static string Text(string s)
    {
        return NeedsQuotes(s) ? Quote(s) : s;
    }

    private static bool NeedsQuotes(string s)
    {
        return s.Length == 0
               || s[0] is ' ' or '\t' or '-' or '#'
               || s[^1] is ' ' or '\t'
               || s is "true" or "false" or "null"
               || IsNumberLike(s)
               || s.AsSpan().IndexOfAny(Special) >= 0;
    }

    /// <summary>Spec 7.1: <c>\\ \" \n \r \t</c>, any other U+0000-U+001F as <c>\uXXXX</c>.</summary>
    private static string Quote(string s)
    {
        var q = new StringBuilder(s.Length + 2).Append('"');
        foreach (var c in s)
            switch (c)
            {
                case '\\': q.Append(@"\\"); break;
                case '"': q.Append("\\\""); break;
                case '\n': q.Append(@"\n"); break;
                case '\r': q.Append(@"\r"); break;
                case '\t': q.Append(@"\t"); break;
                case < ' ': q.Append(@"\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); break;
                default: q.Append(c); break;
            }

        return q.Append('"').ToString();
    }

    /// <summary>Spec 2: no exponent within 1e-6 &lt;= |n| &lt; 1e21, no trailing fractional zeros, -0 as 0.</summary>
    private static string Number(double n, string roundTrip)
    {
        if (!double.IsFinite(n))
            return "null";
        if (n == 0)
            return "0";
        var a = Math.Abs(n);
        return a is >= 1e-6 and < 1e21
            ? Canonical(decimal.Parse(roundTrip, NumberStyles.Float, CultureInfo.InvariantCulture))
            : roundTrip;
    }

    private static string Canonical(decimal d)
    {
        return d == 0 ? "0" : d.ToString("0.############################", CultureInfo.InvariantCulture);
    }

    private static bool IsBareKey(ReadOnlySpan<char> key)
    {
        return key.Length > 0 && (char.IsAsciiLetter(key[0]) || key[0] == '_')
                              && key[1..].IndexOfAnyExcept(KeyTail) < 0;
    }

    /// <summary><c>^[+-]?[0-9]+(\.[0-9]+)?([eE][+-]?[0-9]+)?$</c>: one linear pass, no regex.</summary>
    private static bool IsNumberLike(ReadOnlySpan<char> s)
    {
        if (!SkipDigits(ref s, true))
            return false;
        if (s.Length > 0 && s[0] == '.')
        {
            s = s[1..];
            if (!SkipDigits(ref s, false))
                return false;
        }

        if (s.Length > 0 && s[0] is 'e' or 'E')
        {
            s = s[1..];
            if (!SkipDigits(ref s, true))
                return false;
        }

        return s.IsEmpty;
    }

    /// <summary>Consumes an optional sign (when allowed) and one or more ASCII digits; false when there is no digit.</summary>
    private static bool SkipDigits(ref ReadOnlySpan<char> s, bool signed)
    {
        if (signed && s.Length > 0 && s[0] is '+' or '-')
            s = s[1..];
        var end = s.IndexOfAnyExceptInRange('0', '9');
        if (end == 0 || s.IsEmpty)
            return false;
        s = end < 0 ? [] : s[end..];
        return true;
    }
}