using System.Globalization;
using System.Text.Json;
using AgentsHub.Contracts;
using AgentsHub.Scheduling;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Sessions.HookPerf;

/// <summary>
/// Weekly HookPerfReport over the hook journal: a regressed verb files one task unless one with its title is still
/// open.
/// No journal means no data, never a zero.
/// </summary>
/// <param name="journal">The hook journal's path (HookPerf:Journal); null when not configured.</param>
/// <param name="projectKey">The project the tasks go to (HookPerf:Project); null when not configured: measured, no task filed.</param>
/// <param name="dataDir">Where ResultFile is written.</param>
public sealed class HookPerfJob(IUbtService ubt, string? journal, string? projectKey, string dataDir, TimeProvider time)
    : IJobRunner
{
    public const string JobKind = "hook-perf";
    public const string ResultFile = "hook-perf.json";

    private static readonly IReadOnlyList<ItemStatus> Open =
        [ItemStatus.Open, ItemStatus.InProgress, ItemStatus.Waiting, ItemStatus.Deferred, ItemStatus.Watch];

    /// <summary>Weekly, Sunday 04:45 in the machine's time zone, clear of the restore test.</summary>
    public static JobSeed Seed { get; } = new(JobKind, JobKind, "0 45 4 ? * SUN");

    public string Kind => JobKind;

    /// <summary>The title of a regressed verb's task: a later run finds the open task by it.</summary>
    public static string Title(string verb)
    {
        return $"Hook {verb}: p95 regressed 20 % or more week on week";
    }

    public async Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        var result = await ReportAsync(ct).ConfigureAwait(false);
        Keep(result);
        return new JobOutcome(!string.Equals(result.Outcome, HookPerfResult.OutcomeFailed, StringComparison.Ordinal),
            $"{result.Outcome}: {result.Reason ?? Summary(result)}");
    }

    private async Task<HookPerfResult> ReportAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (journal is null)
            return new HookPerfResult(now, HookPerfResult.OutcomeNoData, "no hook journal is configured (HookPerf:Journal)",
                [], 0, []);
        HookRunRead? read;
        try
        {
            read = HookRunJournal.ReadRecent(journal, now - HookPerfReport.Week - HookPerfReport.Baseline, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new HookPerfResult(now, HookPerfResult.OutcomeFailed, $"{journal} cannot be read: {ex.Message}",
                [], 0, []);
        }

        if (read is null)
            return new HookPerfResult(now, HookPerfResult.OutcomeNoData,
                $"no month file of the last five weeks beside {journal}", [], 0, []);
        var verbs = HookPerfReport.Compare(read.Runs, now);
        var tasks = new List<string>();
        if (projectKey is not null)
            foreach (var regressed in verbs.Where(v => v.Regressed).GroupBy(v => v.Verb, StringComparer.Ordinal))
                tasks.Add(await FileOnceAsync(projectKey, regressed.Key, [.. regressed], ct).ConfigureAwait(false));
        return new HookPerfResult(now, HookPerfResult.OutcomeOk, null, verbs, read.Malformed, tasks);
    }

    private async Task<string> FileOnceAsync(string project, string verb, IReadOnlyList<HookPerfVerb> buckets,
        CancellationToken ct)
    {
        var title = Title(verb);
        var open = await ubt.ListAsync(new TaskQuery(project, Open, null, 200, Grep: title), ct)
            .ConfigureAwait(false);
        if (open.FirstOrDefault(t => string.Equals(t.Title, title, StringComparison.Ordinal)) is { } found)
            return found.DisplayId;
        var figures = string.Join("; ", buckets.Select(b => string.Create(CultureInfo.InvariantCulture,
            $"at {b.Load} load {b.P95:0} ms over {b.Runs} runs against {b.BaselineP95:0} ms over {b.BaselineRuns} runs")));
        var description = string.Create(CultureInfo.InvariantCulture,
            $"The live hook journal's p95 wall time of '{verb}' in the week to {time.GetUtcNow():yyyy-MM-dd}, against the four weeks before (load buckets split at {HookRunJournal.LowLoadPercent} % CPU): {figures}. Filed by the weekly hook-perf job; details in aghub perf and {ResultFile}.");
        var task = await ubt.CreateTaskAsync(new NewTask(project, title, Priority: Priority.P2,
            Description: description), ChangeContext.Hub, ct).ConfigureAwait(false);
        return task.DisplayId;
    }

    private void Keep(HookPerfResult result)
    {
        Directory.CreateDirectory(dataDir);
        var file = Path.Combine(dataDir, ResultFile);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(result));
        File.Move(temp, file, true);
    }

    private string Summary(HookPerfResult r)
    {
        var tasks = projectKey is null
            ? "no task filed: no project is configured (HookPerf:Project)"
            : $"tasks [{string.Join(", ", r.Tasks)}]";
        return string.Create(CultureInfo.InvariantCulture,
            $"{r.Verbs.Count} verb buckets, {r.Verbs.Count(v => v.Regressed)} regressed, {tasks}, {r.Malformed} malformed lines");
    }
}
