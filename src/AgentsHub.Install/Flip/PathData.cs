using System.Globalization;
using System.Text;

namespace AgentsHub.Install.Flip;

/// <summary>Paths as data in messages (never something to paste) and in comparisons.</summary>
public static class PathData
{
    /// <summary>
    ///     Brackets the path and escapes control, format, separator and surrogate characters and the brackets themselves as
    ///     <c>\uXXXX</c>.
    /// </summary>
    public static string Format(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var text = new StringBuilder("[");
        foreach (var c in path)
        {
            if (Escaped(c))
                text.Append(string.Create(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}"));
            else
                text.Append(c);
        }

        return text.Append(']').ToString();
    }

    /// <summary>A lone surrogate means no exact name compares with the value.</summary>
    public static bool HasLoneSurrogate(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var i = 0;
        while (i < value.Length)
        {
            if (char.IsSurrogatePair(value, i))
                i += 2;
            else if (char.IsSurrogate(value[i]))
                return true;
            else
                i++;
        }

        return false;
    }

    private static bool Escaped(char c)
    {
        return char.IsControl(c) || char.IsSurrogate(c) || c is '[' or ']' ||
               char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
    }
}
