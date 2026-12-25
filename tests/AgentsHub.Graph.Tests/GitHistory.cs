using System.Globalization;
using System.Text;

namespace AgentsHub.Graph.Tests;

/// <summary>A history written by one <c>git fast-import</c>, however many commits it has: never a start per commit.</summary>
internal sealed class GitHistory
{
    private readonly List<int> _marks = [];
    private readonly StringBuilder _stream = new();

    public const string Main = "main", Side = "side";

    /// <summary>A change that writes <paramref name="text" /> to a file.</summary>
    public static string Write(string path, string text)
    {
        return $"M 100644 inline {path.Replace('\\', '/')}\n{Data(text)}";
    }

    public static string Delete(string path)
    {
        return $"D {path}\n";
    }

    public static string Rename(string from, string to)
    {
        return $"R {from} {to}\n";
    }

    /// <summary>A submodule's link: a commit in the tree, no file.</summary>
    public static string Gitlink(string path)
    {
        return $"M 160000 {new string('1', 40)} {path}\n";
    }

    /// <summary>Adds a commit by <c>t</c> and returns its number, 1 for the first; <paramref name="from" /> and <paramref name="merge" /> are such numbers.</summary>
    public int Commit(DateTimeOffset at, string subject, string[] changes, string branch = Main, int? from = null,
        int? merge = null)
    {
        var mark = _marks.Count + 1;
        _marks.Add(mark);
        var when = string.Create(CultureInfo.InvariantCulture, $"{at.ToUnixTimeSeconds()} {at:zzz}")
            .Replace(":", "", StringComparison.Ordinal);
        _stream.Append("commit refs/heads/").Append(branch).Append("\nmark :").Append(mark)
            .Append("\nauthor t <t@t> ").Append(when).Append("\ncommitter t <t@t> ").Append(when).Append('\n')
            .Append(Data(subject + "\n"));
        if (from is { } parent)
            _stream.Append("from :").Append(parent).Append('\n');
        if (merge is { } second)
            _stream.Append("merge :").Append(second).Append('\n');
        _stream.AppendJoin("", changes);
        return mark;
    }

    /// <summary>
    /// Makes <paramref name="repo" /> a repository holding these commits, HEAD on <see cref="Main" />, and lets the tests'
    /// container read it unless <paramref name="grant" /> is false. No working file is written and the index stays empty.
    /// Returns the commits' hashes, first commit first.
    /// </summary>
    public string[] Import(string repo, bool grant = true)
    {
        EmptyGitRepo.CopyInto(repo); // as git init -q, without a git start
        File.WriteAllText(Path.Combine(repo, ".git", "HEAD"), $"ref: refs/heads/{Main}\n");
        var marks = Path.Combine(repo, ".git", "aghub-marks");
        TestGit.Checked(GitOnPath.Value!, repo,
            ["fast-import", "--quiet", "--export-marks=" + marks.Replace('\\', '/')], input: _stream.ToString());
        var hashes = File.ReadAllLines(marks).Select(l => l.Split(' '))
            .ToDictionary(m => m[0], m => m[1], StringComparer.Ordinal);
        File.Delete(marks);
        if (grant)
            GitTestContainer.Grant(repo);
        return [.. _marks.Select(m => hashes[$":{m}"])];
    }

    private static string Data(string text)
    {
        return $"data {Encoding.UTF8.GetByteCount(text)}\n{text}\n";
    }
}
