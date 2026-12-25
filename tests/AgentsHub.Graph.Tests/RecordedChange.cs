using System.Globalization;

namespace AgentsHub.Graph.Tests;

/// <summary>
/// One cited file's history and what git answered about it: <c>src/f.cs</c>, 40 lines, lines 5 and 35 changed by commit B,
/// line 20 changed in the working tree. <see cref="SourceHistoryGitTests" /> asks the real git the same and compares.
/// </summary>
internal static class RecordedChange
{
    public const string Path = "src/f.cs";
    public const string FirstHash = "56d0ee82f4f823c17079e107514b98da7edb9e18";
    public const string SecondHash = "6ccd6ce3f05675338383b52e5c95ecb5e5422894";

    public const string CommittedDiff = """
        diff --git a/src/f.cs b/src/f.cs
        index 2227ec4..3579302 100644
        --- a/src/f.cs
        +++ b/src/f.cs
        @@ -2,7 +2,7 @@ line 1
         line 2
         line 3
         line 4
        -line 5
        +line five changed
         line 6
         line 7
         line 8
        @@ -32,7 +32,7 @@ line 31
         line 32
         line 33
         line 34
        -int RescanMinutes = 5;
        +int RescanMinutes = 10;
         line 36
         line 37
         line 38

        """;

    public const string WorkingDiff = """
        diff --git a/a b/b
        index 3579302..9ed345a 100644
        --- a/a
        +++ b/b
        @@ -17,7 +17,7 @@ line 16
         line 17
         line 18
         line 19
        -line 20
        +changed in the tree
         line 21
         line 22
         line 23

        """;

    /// <summary>git's answer to <c>rev-parse --show-object-format</c>.</summary>
    public const string Sha1Format = "sha1\n", Sha256Format = "sha256\n";

    /// <summary>The first commit's time; B came two hours later.</summary>
    public static readonly DateTimeOffset T0 = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    /// <summary>One hour after the first commit: only B is newer.</summary>
    public static readonly DateTimeOffset Since = T0.AddHours(1);

    public static string FirstText { get; } = Lines(40, i => i == 35 ? "int RescanMinutes = 5;" : $"line {i}");

    public static string SecondText { get; } = Lines(40, Committed);

    public static string WorkingText { get; } = Lines(40, i => i == 20 ? "changed in the tree" : Committed(i));

    /// <summary>A line of <c>git log --format=%H%x1f%an%x1f%aI%x1f%s</c>, as the recorded git writes it.</summary>
    public static string LogLine(string hash, DateTimeOffset at, string subject)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{hash}\x1ft\x1f{at.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss}Z\x1f{subject}\n");
    }

    public static string Lines(int count, Func<int, string> line)
    {
        return string.Concat(Enumerable.Range(1, count).Select(i => line(i) + "\n"));
    }

    /// <summary>git's answer to <c>cat-file blob HEAD:path</c> for a file no commit holds.</summary>
    public static RecordedAnswer NotInHead(string path)
    {
        return new RecordedAnswer("", 128, $"fatal: path '{path}' does not exist in 'HEAD'\n");
    }

    /// <summary>git's answers to the questions about this file.</summary>
    public static RecordedGit Git(string scratchRoot)
    {
        return new RecordedGit(scratchRoot)
        {
            Answers =
            {
                ["log"] = new RecordedAnswer(LogLine(SecondHash, T0.AddHours(2), "B")),
                ["rev-list"] = new RecordedAnswer(FirstHash + "\n"),
                ["diff"] = new RecordedAnswer(CommittedDiff),
                ["cat-file"] = new RecordedAnswer(SecondText),
                ["diff --no-index"] = new RecordedAnswer(WorkingDiff, 1) // 1 = the copies differ
            }
        };
    }

    private static string Committed(int line)
    {
        return line switch { 5 => "line five changed", 35 => "int RescanMinutes = 10;", _ => $"line {line}" };
    }
}
