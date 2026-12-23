namespace AgentsHub.Hooks;

/// <summary>Cuts text on a code-point boundary: a cut never leaves half a surrogate pair.</summary>
internal static class CodePoints
{
    /// <summary>
    ///     The first <paramref name="max" /> chars of <paramref name="text" />, one fewer when the last of them is a high
    ///     surrogate whose pair the cut would split (protobuf would send it as U+FFFD).
    /// </summary>
    public static string Head(string text, int max)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= max)
            return text;
        return text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];
    }
}
