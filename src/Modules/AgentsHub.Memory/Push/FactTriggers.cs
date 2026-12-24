using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AgentsHub.Memory.Push;

/// <summary>Rule triggers: a fact is pushed at the PreToolUse call whose tool name and arguments it matches.</summary>
/// <remarks>
/// Tool names are literals or <c>*</c> globs separated by <c>|</c>, never a regex. The argument regex runs without backtracking
/// under a timeout; a timeout matches nothing.
/// </remarks>
/// <param name="limits"><see cref="TriggerLimits.Default"/> when null.</param>
public sealed partial class FactTriggers(TriggerLimits? limits = null)
{
    public const int MaxToolPattern = 200, MaxMatchPattern = 500;

    /// <summary>The most of a tool call's arguments that is matched (the hook sends no more).</summary>
    public const int MaxInputChars = 4000;

    /// <summary>Compiled regexes kept; past this the cache restarts.</summary>
    private const int MaxCached = 512;

    private const RegexOptions MatchOptions =
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    public static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(25);

    /// <summary>The bound for a new pattern on the probe; looser than <see cref="MatchTimeout"/> so a loaded machine does not refuse a sound one.</summary>
    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>Every new pattern must get through this text in time.</summary>
    private static readonly string Probe =
        string.Concat(
            Enumerable.Repeat("git -C C:\\Users\\x\\repo grep -n \"Foo(bar)\" -- src/*.cs | Select-String aaaa 0123 ",
                60))[..MaxInputChars];

    private readonly ConcurrentDictionary<string, Regex> _compiled = new(StringComparer.Ordinal);
    private readonly TimeSpan _matchTimeout = (limits ?? TriggerLimits.Default).MatchTimeout;

    /// <summary>A tool list: names of letters, digits, <c>_</c>, <c>-</c> and <c>*</c>, separated by <c>|</c>.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9_*-]+(\|[A-Za-z0-9_*-]+)*\z")]
    private static partial Regex ToolList();

    /// <summary>Why the trigger cannot be stored, or null: both or neither, within length, and a non-backtracking regex that passes the probe.</summary>
    public static string? Invalid(string? tool, string? match, TimeSpan? probeTimeout = null)
    {
        var timeout = probeTimeout ?? ProbeTimeout;
        if (tool is null && match is null)
            return null;
        if (string.IsNullOrWhiteSpace(tool) || string.IsNullOrWhiteSpace(match))
            return "a rule trigger needs both a tool list and an argument pattern";
        if (tool.Length > MaxToolPattern || match.Length > MaxMatchPattern)
            return
                $"a trigger's tool list is at most {MaxToolPattern} characters and its argument pattern {MaxMatchPattern}";
        if (!ToolList().IsMatch(tool))
            return
                "a trigger's tools are names separated by | (Bash|PowerShell), each literal or a glob with * (mcp__ldr__*), not a regex";
        if (match.Any(c => char.IsControl(c) && c is not '\t'))
            return "a trigger pattern holds no control characters";
        try
        {
            _ = Build(match, timeout).IsMatch(Probe);
        }
        catch (RegexMatchTimeoutException)
        {
            return
                $"the trigger's argument pattern takes longer than {timeout.TotalMilliseconds:0} ms on a {MaxInputChars}-character call";
        }
        catch (NotSupportedException ex)
        {
            // NonBacktracking refuses lookarounds and backreferences
            return
                $"the trigger's argument pattern uses what the hub does not run (no lookaround, no backreference): {ex.Message}";
        }
        catch (ArgumentException ex)
        {
            return $"the trigger's argument pattern is not a regex the hub runs: {ex.Message}";
        }

        return null;
    }

    public static bool ToolMatches(string tool, string toolList)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(toolList);
        foreach (var name in toolList.Split('|'))
            if (name.Contains('*', StringComparison.Ordinal)
                    ? Glob(tool, name)
                    : string.Equals(tool, name, StringComparison.Ordinal))
                return true;
        return false;
    }

    /// <summary>A stored pattern that no longer compiles, or times out, does not fire.</summary>
    public bool Matches(string tool, string input, string toolList, string matchPattern)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!ToolMatches(tool, toolList))
            return false;
        if (input.Length > MaxInputChars)
            input = input[..MaxInputChars];
        try
        {
            return Compiled(matchPattern) is { } m && m.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>The ids that fire and how many were skipped because the budget ran out (fail open).</summary>
    public (IReadOnlyList<long> Fired, int Skipped) FiredBy(string tool, string input,
        IReadOnlyList<(long Id, string Tool, string Match)> rules, TimeSpan budget)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var started = Stopwatch.GetTimestamp();
        var fired = new List<long>();
        for (var i = 0; i < rules.Count; i++)
        {
            if (!ToolMatches(tool, rules[i].Tool))
                continue;
            if (Stopwatch.GetElapsedTime(started) >= budget)
                return (fired, rules.Skip(i).Count(r => ToolMatches(tool, r.Tool)));
            if (Matches(tool, input, rules[i].Tool, rules[i].Match))
                fired.Add(rules[i].Id);
        }

        return (fired, 0);
    }

    private Regex? Compiled(string pattern)
    {
        if (_compiled.TryGetValue(pattern, out var regex))
            return regex;
        try
        {
            regex = Build(pattern, _matchTimeout);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }

        if (_compiled.Count >= MaxCached)
            _compiled.Clear();
        return _compiled.GetOrAdd(pattern, regex);
    }

    private static Regex Build(string pattern, TimeSpan timeout)
    {
        return new Regex(pattern, MatchOptions, timeout);
    }

    /// <summary><c>*</c> is the only wildcard; case matters.</summary>
    private static bool Glob(string name, string glob)
    {
        var parts = glob.Split('*');
        if (!name.StartsWith(parts[0], StringComparison.Ordinal) || !name.EndsWith(parts[^1], StringComparison.Ordinal)
                                                                 || name.Length < parts[0].Length + parts[^1].Length)
            return false;
        var at = parts[0].Length;
        var end = name.Length - parts[^1].Length;
        for (var i = 1; i < parts.Length - 1; i++)
        {
            var found = name.IndexOf(parts[i], at, end - at, StringComparison.Ordinal);
            if (found < 0)
                return false;
            at = found + parts[i].Length;
        }

        return true;
    }
}