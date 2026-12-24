using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     Puts a swap's snapshot back as the database set and keeps the set it replaces. In order: stage the snapshot beside
///     the live set as <c>*.restoring</c> (new files take <c>data\</c>'s access), move the live set into
///     <c>failed-swap\&lt;id&gt;[-n]</c>, database first, count the writes above <c>seq.txt</c> in every set moved aside,
///     rename the staged files in, mark the journal. A rerun after a crash before the mark finishes the restore. Never
///     deletes a database file.
/// </summary>
public static partial class DataRestore
{
    private const string Staged = ".restoring";

    /// <summary>Throws, with nothing moved, when the snapshot cannot be staged or the live set cannot be moved aside.</summary>
    public static async Task<IReadOnlyList<string>> RunAsync(SwapContext context, string snapshot, string id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var files = context.Machine.Files;
        var dataDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(context.DataDir));
        var database = Path.GetFullPath(context.Database);
        var data = Path.GetDirectoryName(database) ?? dataDir;
        var leaf = Path.GetFileName(database);
        var failedRoot = Path.Join(dataDir, "failed-swap");
        var since = long.Parse(Encoding.ASCII.GetString(files.Read(Path.Join(snapshot, SwapSnapshot.SeqFile))).Trim(),
            NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        if (files.Stat(Path.Join(snapshot, leaf)) is null)
            throw new FileNotFoundException($"the snapshot {snapshot} holds no {leaf}", snapshot);

        var staged = Stage(files, snapshot, data, leaf);
        var movedTo = MoveAside(files, database, data, leaf, failedRoot, id);
        var (accepted, problem) = CountSets(context, failedRoot, id, leaf, snapshot, since);
        foreach (var suffix in staged)
            files.Move(Path.Join(data, leaf + suffix + Staged), database + suffix);
        await MarkAsync(context, accepted, ct).ConfigureAwait(false);

        var at = files.Stat(snapshot)?.CreatedUtc.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        List<string> lines = [$"restored the database as the previous build's process left it (snapshot {at} UTC)"];
        var kept = Path.Join(failedRoot, id);
        if (files.Stat(Path.Join(kept, leaf)) is not null)
            lines.Add($"the migrated database is kept at {kept}");
        if (movedTo is not null && !string.Equals(movedTo, kept, StringComparison.OrdinalIgnoreCase))
            lines.Add($"the database this run found in {data} is kept at {movedTo}");
        if (problem is not null)
            lines.Add(problem);
        else
        {
            lines.Add(AcceptedText.Count(accepted.Count.ToString(CultureInfo.InvariantCulture), accepted.First, accepted.Last));
            if (accepted.Count > 0)
                lines.Add(AcceptedText.Alarm(accepted.Dirs, leaf));
        }

        return lines;
    }

    private static List<string> Stage(IFiles files, string snapshot, string data, string leaf)
    {
        List<string> staged = [];
        try
        {
            foreach (var suffix in SwapSnapshot.Suffixes)
            {
                var to = Path.Join(data, leaf + suffix + Staged);
                // leftovers of an earlier attempt are its own copies of the snapshot
                if (files.Stat(to) is not null)
                    files.Delete(to);
                var from = Path.Join(snapshot, leaf + suffix);
                if (files.Stat(from) is not { IsDirectory: false })
                    continue;
                files.Copy(from, to);
                staged.Add(suffix);
            }
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            Unstage(files, data, leaf);
            throw new IOException($"the snapshot could not be staged in {data}: {StepFailure.Message(e)}", e);
        }

        return staged;
    }

    private static void Unstage(IFiles files, string data, string leaf)
    {
        foreach (var suffix in SwapSnapshot.Suffixes)
        {
            var path = Path.Join(data, leaf + suffix + Staged);
            if (files.Stat(path) is not null)
                files.Delete(path);
        }
    }

    /// <summary>Null when there was no live set.</summary>
    private static string? MoveAside(IFiles files, string database, string data, string leaf, string failedRoot, string id)
    {
        var live = SwapSnapshot.Suffixes.Where(s => files.Stat(database + s) is { IsDirectory: false }).ToList();
        if (live.Count == 0)
            return null;
        var target = Path.Join(failedRoot, id);
        var n = 0;
        while (live.Any(s => files.Stat(Path.Join(target, leaf + s)) is not null))
            target = Path.Join(failedRoot, string.Create(CultureInfo.InvariantCulture, $"{id}-{++n}"));
        var made = files.Stat(target) is null;
        if (files.Stat(failedRoot) is null)
            files.CreateDirectory(failedRoot);
        if (made)
            files.CreateDirectory(target);
        List<string> moved = [];
        try
        {
            foreach (var suffix in live)
            {
                files.Move(database + suffix, Path.Join(target, leaf + suffix));
                moved.Add(suffix);
            }
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            var back = MoveBack(files, database, target, leaf, moved);
            // only an empty directory this call made goes, never one holding a database file
            if (made && files.List(target).Count == 0)
                files.DeleteTree(target);
            Unstage(files, data, leaf);
            var stays = back.Count > 0 ? "; " + string.Join("; ", back) : "";
            throw new IOException($"the live database could not be moved aside into {target}: {StepFailure.Message(e)}{stays}", e);
        }

        return target;
    }

    private static List<string> MoveBack(IFiles files, string database, string target, string leaf, List<string> moved)
    {
        List<string> stays = [];
        for (var i = moved.Count - 1; i >= 0; i--)
        {
            try
            {
                files.Move(Path.Join(target, leaf + moved[i]), database + moved[i]);
            }
            catch (Exception e) when (StepFailure.Is(e))
            {
                stays.Add($"{leaf}{moved[i]} stays in {target} ({StepFailure.Message(e)})");
            }
        }

        return stays;
    }

    private static (Accepted Accepted, string? Problem) CountSets(SwapContext context, string failedRoot, string id, string leaf,
        string snapshot, long since)
    {
        var files = context.Machine.Files;
        try
        {
            // a listing that fails is a count that failed, never a count of 0
            var sets = files.Stat(failedRoot) is null
                ? []
                : files.List(failedRoot)
                    .Where(d => SetOf(Path.GetFileName(d), id) is not null && files.Stat(Path.Join(d, leaf)) is { IsDirectory: false })
                    .OrderBy(d => SetOf(Path.GetFileName(d), id))
                    .ToList();
            var accepted = new Accepted(0, 0, 0, []);
            foreach (var set in sets)
            {
                var rows = context.Data.CountAccepted(set, leaf, snapshot, since);
                if (rows.Count <= 0)
                    continue;
                accepted = new Accepted(accepted.Count + rows.Count,
                    accepted.Count > 0 ? Math.Min(accepted.First, rows.First) : rows.First,
                    Math.Max(accepted.Last, rows.Last), [.. accepted.Dirs, set]);
            }

            return (accepted, null);
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            return (new Accepted(-1, 0, 0, []),
                $"the writes accepted since the snapshot could not be counted ({StepFailure.Message(e)}): count the log_Change rows above Seq {since} in {failedRoot}\\{id}* by hand");
        }
    }

    /// <summary>0 for the swap's own set, n for <c>&lt;id&gt;-&lt;n&gt;</c>; null for another directory.</summary>
    private static int? SetOf(string name, string id)
    {
        if (string.Equals(name, id, StringComparison.OrdinalIgnoreCase))
            return 0;
        return name.StartsWith(id + "-", StringComparison.OrdinalIgnoreCase) && Number().IsMatch(name[(id.Length + 1)..])
            ? int.Parse(name[(id.Length + 1)..], NumberStyles.None, CultureInfo.InvariantCulture)
            : null;
    }

    /// <summary>After the mark, a repair whose registration rules out the new build repeats this count instead of restoring again.</summary>
    private static async Task MarkAsync(SwapContext context, Accepted accepted, CancellationToken ct)
    {
        if (context.Machine.Files.Stat(context.Journal) is null ||
            SwapJournalFile.TryRead(context.Machine.Files, context.Journal) is not { } entry)
            return;
        entry["restored"] = context.Machine.Time.GetUtcNow().UtcDateTime.ToString("o", CultureInfo.InvariantCulture);
        entry["accepted"] = accepted.Count < 0
            ? new JsonObject { ["n"] = AcceptedText.NotCounted, ["dirs"] = new JsonArray() }
            : new JsonObject
            {
                ["n"] = accepted.Count,
                ["a"] = accepted.First,
                ["b"] = accepted.Last,
                ["dirs"] = new JsonArray([.. accepted.Dirs.Select(d => (JsonNode?)JsonValue.Create(d))]),
            };
        await SwapJournalFile.WriteAsync(context.Machine, context.Journal, entry, ct).ConfigureAwait(false);
    }

    [GeneratedRegex(@"^\d+$", RegexOptions.None, 1000)]
    private static partial Regex Number();

    private sealed record Accepted(long Count, long First, long Last, IReadOnlyList<string> Dirs);
}
