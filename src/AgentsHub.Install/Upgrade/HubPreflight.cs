using AgentsHub.Install.Schema;
using AgentsHub.Install.Settings;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     Tries the new build's migration on a copy of the verified backup before anything stops. The copy lies under
///     <c>&lt;DataDir&gt;\preflight\&lt;id&gt;</c> (never %TEMP%) and is removed; exit 0 with the verb's line is required.
/// </summary>
public static class HubPreflight
{
    /// <summary>Must equal the line of the core's Preflight.Verified.</summary>
    public const string Verified = "preflight: migrated copy verified";

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(600);

    /// <summary>Throws with the problem lines.</summary>
    public static async Task<(IReadOnlyList<string> Lines, SchemaSnapshot Expected)> RunAsync(SwapContext context, string exe,
        string copy, IReadOnlyList<string> switches, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(switches);
        var files = context.Machine.Files;
        var id = Guid.NewGuid().ToString("N");
        var dir = Path.Join(Path.TrimEndingDirectorySeparator(Path.GetFullPath(context.DataDir)), "preflight", id);
        try
        {
            files.CreateDirectory(Path.GetDirectoryName(dir)!); // dir is <DataDir>\preflight\<id>: it has a parent
            files.CreateDirectory(dir);
            var db = Path.Join(dir, "hub.db");
            files.Copy(copy, db);
            List<string> arguments = ["preflight", "--data", db];
            if (switches.Count > 0)
                arguments.AddRange(["--enable", string.Join(',', switches)]);
            var run = await HubCli.RunAsync(context.Machine, context.BinDir, exe, arguments, ChildSettings(db, context.PipeName, id),
                dir, Timeout, ct).ConfigureAwait(false);
            if (run.TimedOut)
                throw new TimeoutException($"preflight: the build did not finish in {Timeout.TotalSeconds:0} s (its process tree was killed)");
            var output = Lines(run.Output);
            if (run.ExitCode == 0 && output.Contains(Verified, StringComparer.Ordinal))
                return (output, context.Data.Schema(db));
            var couldNot = run.ExitCode == 2 ? ": it could not run" : "";
            List<string> problems = run.ExitCode == 0
                ? [.. output, $"the preflight exited 0 without the line '{Verified}': not a verified copy"]
                : [.. Lines(run.Error), .. output, $"the preflight exited {run.ExitCode}{couldNot}"];
            throw new InvalidOperationException(string.Join('\n', problems));
        }
        finally
        {
            if (files.Stat(dir) is not null)
                files.DeleteTree(dir);
        }
    }

    /// <summary>
    ///     The child gets the copy, its own pipe, no queue or backups and every switch off, so a build without the verb, which
    ///     starts a whole hub instead, runs on that file and nothing else.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> ChildSettings(string db, string pipeName, string id)
    {
        var set = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Hub__DataPath"] = db,
            ["Hub__PipeName"] = $"{pipeName}.preflight-{id}",
            ["Hub__QueueDir"] = "",
            ["Hub__BackupDir"] = "",
        };
        foreach (var name in HubSwitches.Names)
            set[HubSwitches.Key(name)] = "false";
        return set;
    }

    private static List<string> Lines(string text)
    {
        return [.. text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0)];
    }
}
