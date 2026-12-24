using System.Globalization;
using System.Text.RegularExpressions;
using AgentsHub.Storage;

namespace AgentsHub.Ubt;

/// <summary>A reference to a task: <c>DEMO-12</c> (display id), <c>DEMO-?a1b2c3</c> or <c>?-?a1b2c3</c> (offline placeholder) or <c>#123</c> (internal id).</summary>
public readonly partial record struct TaskRef(string Text)
{
    /// <exception cref="RefusedException">The text is none of the three forms.</exception>
    public bool IsPlaceholder => Kind() == TaskRefKind.Placeholder;

    /// <summary>A lower-case project key is the same key. Every id a client sends passes here.</summary>
    /// <exception cref="RefusedException">The text is none of the three forms.</exception>
    public static TaskRef Parse(string s)
    {
        var r = new TaskRef(s is not null && KeyPrefix().Match(s) is { Success: true } key
            ? key.Value.ToUpperInvariant() + s[key.Length..]
            : s!);
        r.Kind();
        return r;
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]{1,9}(?=-)")]
    private static partial Regex KeyPrefix();

    /// <summary>Also run on use, so a ref built with the constructor is checked too.</summary>
    internal TaskRefKind Kind()
    {
        return Text switch
        {
            null => throw new RefusedException("empty task id"),
            _ when DisplayPattern().IsMatch(Text) => TaskRefKind.Display,
            _ when PlaceholderPattern().IsMatch(Text) => TaskRefKind.Placeholder,
            _ when IdPattern().IsMatch(Text) => TaskRefKind.Id,
            _ => throw new RefusedException($"not a task id: '{Text}' (expected KEY-12, KEY-?abc123 or #123)")
        };
    }

    internal (string Key, long Number) Display()
    {
        var m = DisplayPattern().Match(Text);
        return (m.Groups[1].Value, long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    internal long Id()
    {
        return long.Parse(Text.AsSpan(1), CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^([A-Z][A-Z0-9]{1,9})-([0-9]{1,18})\z")]
    private static partial Regex DisplayPattern();

    // the key is ? when the client did not know the project
    [GeneratedRegex(@"^(?:[A-Z][A-Z0-9]{1,9}|\?)-\?[a-z0-9]{6}\z")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"^#[0-9]{1,18}\z")]
    private static partial Regex IdPattern();
}