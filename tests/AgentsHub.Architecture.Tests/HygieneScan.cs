using System.Text;
using System.Text.RegularExpressions;

namespace AgentsHub.Architecture.Tests;

/// <summary>
///     Finds what the tracked files must not hold: a citation of a private tracker's task id or of a plan's task, by text
///     and by file name, and a comment marker written twice. The trackers' prefixes are the machine's own
///     (<see cref="ListName" />); without them the other forms are still found.
/// </summary>
internal sealed partial class HygieneScan
{
    /// <summary>Ignored by git, at the root of the checkout: one task-id prefix per line, <c>#</c> starts a comment line.</summary>
    public const string ListName = "task-prefixes.local.txt";

    private static readonly string[] Trees = ["src", "tests", "web", "deploy", "tools", "schema"];

    private readonly Regex[] _textRules;
    private readonly Regex[] _nameRules;

    public HygieneScan(IReadOnlyList<string> taskPrefixes)
    {
        TaskPrefixes = taskPrefixes;
        _textRules = [PlanTask(), DoubledMarker(), .. TaskIds(taskPrefixes, TaskId)];
        _nameRules = [NamedPlanTask(), .. TaskIds(taskPrefixes, NamedTaskId)];
    }

    public IReadOnlyList<string> TaskPrefixes { get; }

    /// <summary>The scan with the prefixes of <paramref name="root" />'s list, else of the main checkout's (a new worktree has no ignored files), or with none when there is no list. A list that names none, or a line that is no prefix, throws: it would check less than its owner believes.</summary>
    public static HygieneScan Load(string root)
    {
        var path = Path.Combine(root, ListName);
        if (!File.Exists(path))
            path = Path.Combine(MainCheckout(root), ListName);
        if (!File.Exists(path))
            return new HygieneScan([]);
        var lines = File.ReadAllLines(path).Select((line, i) => (Text: line.Trim(), Number: i + 1))
            .Where(l => l.Text.Length > 0 && l.Text[0] != '#').ToList();
        if (lines.Count == 0)
            throw new InvalidOperationException($"{ListName} names no prefix: fill it or delete it");
        foreach (var (text, number) in lines)
            if (!Prefix().IsMatch(text))
                throw new InvalidOperationException($"{ListName} line {number} is not a prefix (a letter, then letters or digits; no dash)");
        return new HygieneScan([.. lines.Select(l => l.Text)]);
    }

    private static string MainCheckout(string root)
    {
        var common = TestGit.Checked("git", root, ["rev-parse", "--path-format=absolute", "--git-common-dir"]).Trim();
        return Path.GetDirectoryName(Path.GetFullPath(common))!; // not null: a .git directory is never a drive's root
    }

    /// <summary>The number of tracked files under <see cref="Trees" /> and their findings, as <c>file:line: text</c>.</summary>
    public (int Files, IReadOnlyList<string> Findings) Tracked(string root)
    {
        var files = TestGit.Checked("git", root, ["ls-files", "-z", "--", .. Trees])
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return (files.Length, [.. files.SelectMany(f => InName(f).Concat(InFile(root, f)))]);
    }

    public IEnumerable<string> InText(string file, string text)
    {
        return text.Split('\n').Select((line, i) => (line, number: i + 1))
            .Where(x => _textRules.Any(r => r.IsMatch(x.line)))
            .Select(x => $"{file}:{x.number}: {Excerpt(x.line)}");
    }

    private IEnumerable<string> InName(string file)
    {
        return _nameRules.Any(r => r.IsMatch(file)) ? [$"{file}:0: the file name cites a task"] : [];
    }

    private IEnumerable<string> InFile(string root, string file)
    {
        var path = Path.Combine(root, file);
        return File.Exists(path) // deleted, the deletion not staged yet
            ? Decodings(path).SelectMany(text => InText(file, text)).Distinct(StringComparer.Ordinal)
            : [];
    }

    /// <summary>The file by its BOM, else UTF-8; one that holds a NUL may be UTF-16 without a BOM, so it is read as that too.</summary>
    private static IEnumerable<string> Decodings(string path)
    {
        var text = File.ReadAllText(path);
        if (!text.Contains('\0', StringComparison.Ordinal))
            return [text];
        var bytes = File.ReadAllBytes(path);
        return [text, Encoding.Unicode.GetString(bytes), Encoding.BigEndianUnicode.GetString(bytes)];
    }

    private static string Excerpt(string line)
    {
        var t = line.Trim();
        return t.Length <= 160 ? t : t[..160] + "...";
    }

    private static IEnumerable<Regex> TaskIds(IReadOnlyList<string> prefixes, Func<string, string> pattern)
    {
        if (prefixes.Count == 0)
            return [];
        var any = $"(?:{string.Join('|', prefixes.Select(Regex.Escape))})";
        return [new Regex(pattern(any), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))];
    }

    /// <summary>The last letter or digit of an escape (<c>\n</c>, <c>\u00ab</c>, <c>%20</c>) right before the id does not hide it.</summary>
    private static string TaskId(string prefix)
    {
        return @"(?:(?<![a-z0-9])|(?<=\\[nrt])|(?<=\\u[0-9a-f]{4})|(?<=%[0-9a-f]{2}))" + prefix + @"[-_]\d+[a-z]?(?![a-z0-9])";
    }

    /// <summary>A file name also drops the dash.</summary>
    private static string NamedTaskId(string prefix)
    {
        return "(?<![a-z0-9])" + prefix + @"[-_]?\d+";
    }

    [GeneratedRegex(@"^[a-z][a-z0-9]*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Prefix();

    /// <summary>
    ///     Not a reference: a whole literal or element text (a sample title, a drawn count), a version, the hub's own
    ///     "was changed by another write" error, the decision map's "rows: task 3" count.
    /// </summary>
    [GeneratedRegex("""
                    (?<!["'`>]) (?<!rows:[ ]) \b tasks?[ ][1-9]\d*[a-z]? \b (?!\.\d+\.\d | [ ]was[ ]changed[ ]by)
                    | (?<!rows:[ ]) \b tasks?[ ][1-9]\d*[a-z]? \b (?!["'`<] | \.\d+\.\d | [ ]was[ ]changed[ ]by)
                    """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PlanTask();

    [GeneratedRegex(@"(?<![a-z0-9])tasks?[-_ ]?[1-9]\d*[a-z]?(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NamedPlanTask();

    [GeneratedRegex(@"(?:^|\s)///?[ \t]+///?(?:\s|$)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DoubledMarker();
}
