namespace MemorySeed;

public static class SeedGuard
{
    private const string DataKey = "Hub:DataPath";
    private const string PipeKey = "Hub:PipeName";

    public static IReadOnlyList<string> InstalledDataDirs { get; } =
    [
        Environment.ExpandEnvironmentVariables(@"%ProgramData%\AgentsHub"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AgentsHub")
    ];

    /// <summary>
    /// Why the seed must not run with <paramref name="hubArgs" />, as one sentence; null when it may: the arguments name, each exactly once and as <c>--key=value</c>, a <c>Hub:DataPath</c> outside every folder of <paramref name="installedDataDirs" /> and a <c>Hub:PipeName</c> that is not the installed hub's.
    /// The configuration reads keys without case and takes the last value given, so any second mention of a key is refused. A link or a short (8.3) name into the folder is not followed.
    /// </summary>
    public static string? Refusal(IReadOnlyList<string> hubArgs, IEnumerable<string> installedDataDirs)
    {
        ArgumentNullException.ThrowIfNull(hubArgs);
        ArgumentNullException.ThrowIfNull(installedDataDirs);

        // "--key" alone takes the next argument as its value: a "--Hub:DataPath=..." after it would never be read
        if (hubArgs.FirstOrDefault(a => !a.Contains('=', StringComparison.Ordinal)) is { } bare)
            return $"'{bare}' has no value: write every hub config argument once, as --key=value";

        if (Once(hubArgs, DataKey, "<test database>", out var data) is { } noData)
            return noData;
        var full = Full(data);
        foreach (var dir in installedDataDirs.Select(Full))
            if (full.Equals(dir, StringComparison.OrdinalIgnoreCase) ||
                full.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return
                    $"--{DataKey}={data} is inside the installed hub's data folder {dir}: MemorySeed runs over a test database only";

        if (Once(hubArgs, PipeKey, "<a pipe of the test's own>", out var pipe) is { } noPipe)
            return
                $"{noPipe} (without it the seed serves the installed hub's pipe {AgentsHub.Core.Program.DefaultPipeName})";
        if (pipe.Equals(AgentsHub.Core.Program.DefaultPipeName, StringComparison.OrdinalIgnoreCase)
            || pipe.StartsWith(AgentsHub.Core.Program.DefaultPipeName + ".swap-", StringComparison.OrdinalIgnoreCase))
            return $"--{PipeKey}={pipe} is the installed hub's pipe: MemorySeed serves a pipe of the test's own";
        return null;
    }

    private static string? Once(IReadOnlyList<string> args, string key, string what, out string value)
    {
        value = "";
        var given = args.Select(a =>
                a.StartsWith("--", StringComparison.Ordinal) ? a[2..] :
                a.StartsWith('/') || a.StartsWith('-') ? a[1..] : a)
            .Select(a => a.Split('=', 2))
            .Where(p => p[0].Equals(key, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (given.Count > 1)
            return $"--{key} is given {given.Count} times: write it once, as --{key}={what}";
        if (given.Count == 1 && given[0].Length == 1)
            return $"--{key} has no value: write it once, as --{key}={what}";
        if (given.Count == 0 || given[0][1].Length == 0)
            return $"--{key}={what} is required";
        value = given[0][1];
        return null;
    }

    private static string Full(string path)
    {
        var expanded = Environment.ExpandEnvironmentVariables(path);
        if (expanded.StartsWith(@"\\?\", StringComparison.Ordinal) &&
            !expanded.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            expanded = expanded[4..];
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(expanded));
    }
}