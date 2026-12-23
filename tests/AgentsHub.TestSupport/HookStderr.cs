using System.Text.RegularExpressions;

namespace AgentsHub.TestSupport;

/// <summary>The stderr of a spawned hook. Linked into AgentsHub.Cli.Tests, which does not reference this project.</summary>
public static partial class HookStderr
{
    /// <summary>
    ///     A loaded machine may outlast the 100 ms cap of the run journal; the hook then says so in one stderr line, which is no
    ///     output of the verb (the cap itself: HookRunLogTests, on a fake clock). Any other journal failure stays.
    /// </summary>
    public static string WithoutJournalCap(string stderr)
    {
        return JournalCap().Replace(stderr, "");
    }

    [GeneratedRegex(@"^aghub hook [a-z -]+: run journal not written: the write outlasted \d+ ms\r?\n", RegexOptions.Multiline, 1000)]
    private static partial Regex JournalCap();
}
