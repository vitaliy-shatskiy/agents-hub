namespace AgentsHub.Install;

/// <summary>A verb's run: its lines and its exit (0 done, 1 failed, refused or something remains, 2 blocked with nothing changed).</summary>
public sealed record VerbRun(int Exit, IReadOnlyList<string> Lines)
{
    public const int Clean = 0;
    public const int Remains = 1;
    public const int Blocked = 2;

    /// <summary>Starts every line naming what a run left: the uninstall strips it to list them, the exit reads it.</summary>
    public const string RemainsPrefix = "REMAINS: ";

    public const string DryRunLine = "dry run: nothing was changed. Apply: the same command with --apply";

    public static VerbRun Block(int exit, string why)
    {
        return new VerbRun(exit, [$"blocked: {why}; nothing was changed"]);
    }

    public static int ExitOf(IEnumerable<string> lines)
    {
        return lines.Any(IsRemains) ? Remains : Clean;
    }

    public static bool IsRemains(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.StartsWith(RemainsPrefix, StringComparison.Ordinal);
    }
}
