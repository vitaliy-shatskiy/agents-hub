using AgentsHub.Contracts;

namespace AgentsHub.Hooks;

// What a prompt or a brief says to the hooks: its goal, whether anyone typed it, its words, what it names (anchors) and the touched path.
public static partial class HookCommand
{
    /// <summary>
    ///     What <paramref name="prompt" /> offers as the session's goal, as one line (<see cref="GoalPin.OneLine" />), and
    ///     whether it replaces the current one; null when it offers none. <c>/goal text</c> replaces with <c>text</c>,
    ///     <c>/goal</c> alone offers nothing, a clearing word replaces with empty. A bare slash command and a prompt that
    ///     opens with a tag (Claude Code writes those for command output, reminders and reports) offer nothing. Any other
    ///     prompt offers its start, which the hub keeps only on the first turn it records for the session.
    /// </summary>
    public static (string Text, bool Replaces)? Goal(string? prompt)
    {
        var text = prompt.AsSpan().Trim();
        if (text.Length > MaxPromptChars)
            text = text[..MaxPromptChars];
        if (text.IsEmpty || OpensWithTag(text))
            return null;
        if (text[0] == '/' && SlashCommandGoal(text) is (true, var offer))
            return offer;
        return GoalPin.OneLine(text) is { Length: > 0 } line ? (line, false) : null;
    }

    /// <summary>Whether <paramref name="text" /> opens with a tag: <c>&lt;</c> and a letter, <c>/</c>, <c>!</c> or <c>?</c>.</summary>
    private static bool OpensWithTag(ReadOnlySpan<char> text)
    {
        return text[0] == '<' && text.Length > 1 && (char.IsAsciiLetter(text[1]) || text[1] is '/' or '!' or '?');
    }

    /// <summary>
    ///     What a prompt that opens with <c>/</c> offers as a command: decided for <c>/goal</c> (<see cref="GoalCommand" />)
    ///     and for a bare command (nothing); not decided for a path or a command with arguments, whose start then offers.
    /// </summary>
    private static (bool Decided, (string Text, bool Replaces)? Offer) SlashCommandGoal(ReadOnlySpan<char> text)
    {
        var end = 1;
        while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] is '-' or '_' or ':' or '.'))
            end++;
        // A command name runs to the end or to whitespace: /usr/bin/x is a path, not a command.
        if (end == 1 || (end < text.Length && !char.IsWhiteSpace(text[end])))
            return (false, null);
        var arguments = text[end..].Trim();
        if (text[1..end].Equals("goal", StringComparison.OrdinalIgnoreCase))
            return (true, GoalCommand(GoalPin.OneLine(arguments)));
        return (arguments.IsEmpty, null);
    }

    /// <summary>What <c>/goal</c> with these arguments (one line) offers: a clearing word replaces the goal with none.</summary>
    private static (string Text, bool Replaces)? GoalCommand(string set)
    {
        if (set.Length == 0)
            return null;
        return GoalClears.Contains(set, StringComparer.OrdinalIgnoreCase) ? ("", true) : (set, true);
    }

    /// <summary>
    ///     Whether <paramref name="prompt" />, past leading whitespace, opens with one of <see cref="NotTypedTags" /> (any
    ///     case) ended by <c>&gt;</c>, <c>/</c> or whitespace.
    /// </summary>
    public static bool IsNotTyped(string? prompt)
    {
        var text = prompt.AsSpan().TrimStart();
        foreach (var tag in NotTypedTags)
        {
            if (text.Length <= tag.Length || !text.StartsWith(tag, StringComparison.OrdinalIgnoreCase))
                continue;
            var next = text[tag.Length];
            if (next is '>' or '/' || char.IsWhiteSpace(next))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The event's file path as the hub is asked about it: full, <c>.</c> and <c>..</c> resolved. Null for anything but a
    ///     fully qualified path of sane length without control characters; the file itself is never opened.
    /// </summary>
    public static string? TouchedPath(string? raw)
    {
        if (raw is not { Length: > 0 and <= MaxPath } || raw.Any(char.IsControl) || !Path.IsPathFullyQualified(raw))
            return null;
        try
        {
            return Path.GetFullPath(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Whether <paramref name="fullPath" /> is a markdown file below a directory named <c>memory</c>. Only a filter that
    ///     spares the hub a call per ordinary write: the hub ignores paths outside the memory directories it knows.
    /// </summary>
    public static bool IsMemoryCard(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        var parts = fullPath.Split(PathSeparators);
        return parts[^1].EndsWith(".md", StringComparison.OrdinalIgnoreCase)
               && parts.AsSpan(0, parts.Length - 1).Contains(MemoryDirectory, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     The first <see cref="MaxWords" /> different words of 4+ letters in the first <see cref="MaxPromptChars" />
    ///     characters of <paramref name="prompt" />, punctuation around them removed.
    /// </summary>
    public static IReadOnlyList<string> Words(string? prompt)
    {
        var words = new List<string>();
        if (prompt is null)
            return words;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in prompt[..Math.Min(prompt.Length, MaxPromptChars)]
                     .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var word = token.Trim(token.Where(c => !char.IsLetterOrDigit(c)).Distinct().ToArray());
            if (word.Length <= MaxWordLength && word.Count(char.IsLetter) >= MinWordLetters && seen.Add(word))
                words.Add(word);
            if (words.Count == MaxWords)
                break;
        }

        return words;
    }

    /// <summary>
    ///     What the first <see cref="MaxPromptChars" /> characters of <paramref name="prompt" /> name, at most
    ///     <see cref="MaxAnchors" /> of each, once each: task ids (<c>KEY-n</c>), file paths (a token with a separator and an
    ///     extension, full or under <paramref name="cwd" />, never a URL) and fact ids (<c>F-n</c>). Surrounding quotes,
    ///     brackets and punctuation are dropped; no file is opened. With <paramref name="projectKeys" /> known, a task id
    ///     needs one of them, so <c>UTF-8</c> or <c>SHA-256</c> is not sent.
    /// </summary>
    public static (IReadOnlyList<string> Tasks, IReadOnlyList<string> Paths, IReadOnlyList<string> Facts) Anchors(
        string? prompt, string? cwd,
        IReadOnlySet<string>? projectKeys = null)
    {
        var (tasks, paths, facts) = (new List<string>(), new List<string>(), new List<string>());
        if (prompt is null)
            return (tasks, paths, facts);
        foreach (var token in prompt[..Math.Min(prompt.Length, MaxPromptChars)]
                     .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var core = token.Trim(AnchorWrap).TrimEnd(AnchorEnd).Trim(AnchorWrap);
            var dash = IdDash(core);
            if (dash > 0)
            {
                var key = core.AsSpan(0, dash);
                if (key is "F")
                    Add(facts, core);
                else if (IsTaskKey(key, projectKeys))
                    Add(tasks, core);
            }
            else if (PathAnchor(core, cwd) is { } path)
            {
                Add(paths, path);
            }
        }

        return (tasks, paths, facts);

        static void Add(List<string> list, string item)
        {
            if (list.Count < MaxAnchors && !list.Contains(item, StringComparer.OrdinalIgnoreCase))
                list.Add(item);
        }
    }

    /// <summary>The dash of an id <c>KEY-n</c> (one to nine digits after it); -1 when <paramref name="core" /> is none.</summary>
    private static int IdDash(string core)
    {
        var dash = core.LastIndexOf('-', StringComparison.Ordinal);
        return dash > 0 && core.Length - dash is > 1 and <= 10 &&
               core.AsSpan(dash + 1).IndexOfAnyExceptInRange('0', '9') < 0
            ? dash
            : -1;
    }

    /// <summary>
    ///     Whether <paramref name="key" /> is a project key: two or more capitals and digits, a capital first, and one of
    ///     <paramref name="projectKeys" /> when any is known.
    /// </summary>
    private static bool IsTaskKey(ReadOnlySpan<char> key, IReadOnlySet<string>? projectKeys)
    {
        return key.Length >= 2 && char.IsAsciiLetterUpper(key[0]) && key.IndexOfAnyExcept(AnchorKey) < 0
               && (projectKeys is not { Count: > 0 } || projectKeys.Contains(key.ToString()));
    }

    /// <summary>
    ///     The full path <paramref name="core" /> names (a separator and an extension, taken from <paramref name="cwd" />
    ///     when relative; never a URL); null when it names none.
    /// </summary>
    private static string? PathAnchor(string core, string? cwd)
    {
        if (core.Length > MaxPath || core.AsSpan().IndexOfAny('/', '\\') < 0 ||
            core.Contains("://", StringComparison.Ordinal))
            return null;
        if (Path.GetExtension(core) is not { Length: > 1 and <= 9 } extension ||
            extension.AsSpan(1).IndexOfAnyExcept(AnchorExtension) >= 0)
            return null;
        return TouchedPath(Path.IsPathFullyQualified(core) || cwd is null || !Path.IsPathFullyQualified(cwd)
            ? core
            : Path.Combine(cwd, core));
    }
}
