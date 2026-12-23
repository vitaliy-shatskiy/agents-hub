using System.Text.RegularExpressions;
using AgentsHub.Scheduling.Domain;
using AgentsHub.Scheduling.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace AgentsHub.Scheduling;

/// <summary>A job the hub seeds at start (config <c>Jobs:</c>).</summary>
public sealed record JobSeed(string Name, string Kind, string Cron, string? ArgsJson = null);

/// <summary>What a seeding did: jobs upserted, user-disabled jobs left disabled, seeds skipped because no runner of their kind is compiled in.</summary>
public sealed record SeedReport(
    IReadOnlyList<string> Upserted,
    IReadOnlyList<string> KeptDisabled,
    IReadOnlyList<string> Skipped);

/// <summary>The window a missed job fires in after the start (D69).</summary>
public sealed record HubJobsOptions(TimeSpan MinStagger, TimeSpan MaxStagger)
{
    public static HubJobsOptions Default { get; } = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30));

    /// <summary>A catch-up is skipped when the next regular fire comes within the stagger window plus this margin.</summary>
    public static TimeSpan CatchUpMargin { get; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Jobs are defined in <c>sched_Job</c> (D69) and run by Quartz.NET from memory. A periodic job whose fire time passed while the hub
/// was down fires once after the start, staggered, never once per missed slot.
/// </summary>
public sealed partial class HubJobs : IHubJobs, IAsyncDisposable
{
    private readonly HubJobsOptions _options;
    private readonly HubReader _reader;
    private readonly IReadOnlyDictionary<string, IJobRunner> _runners;
    private readonly Dictionary<string, SemaphoreSlim> _running = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;

    private readonly HubWriter _writer;
    private QuartzHost? _host;

    public HubJobs(HubWriter writer, HubReader reader, IEnumerable<IJobRunner> runners, TimeProvider time,
        HubJobsOptions? options = null)
    {
        if (options is not null && (options.MinStagger < TimeSpan.Zero || options.MaxStagger < options.MinStagger))
            throw new ArgumentException("the stagger window must be 0 <= min <= max", nameof(options));
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(runners);
        _writer = writer;
        _reader = reader;
        _time = time;
        _options = options ?? HubJobsOptions.Default;
        _runners = runners.ToDictionary(r => r.Kind, StringComparer.Ordinal);
        writer.Register<SchedulingDbContext>(o => new SchedulingDbContext(o));
    }

    /// <summary>Times are in the machine's time zone; minutes are spread so two jobs do not start together.</summary>
    public static IReadOnlyList<JobSeed> DefaultSeeds { get; } =
    [
        new("index", "index", "0 5 * * * ?"),
        new("run-checks", "run-checks", "0 35 * * * ?"),
        new("embed", "embed", "0 0/5 * * * ?"),
        new("atlas-refresh", "atlas-refresh", "0 30 3 * * ?")
    ];

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
            await _host.DisposeAsync().ConfigureAwait(false);
        _host = null;
    }

    public async Task<JobView> UpsertAsync(string name, string kind, string cron, string? argsJson, ChangeContext ctx,
        CancellationToken ct)
    {
        Validate(name, kind, cron);
        var view = await _writer.WriteAsync(ctx, async (s, c) =>
        {
            var db = s.Db<SchedulingDbContext>();
            var job = await db.Jobs.SingleOrDefaultAsync(j => j.Name == name, c).ConfigureAwait(false);
            if (job is not null && job.Kind != kind)
                throw new RefusedException($"job {name} is of kind {job.Kind}, not {kind}");
            if (job is not null && job.Cron == cron && job.ArgsJson == argsJson)
                return
                    (View(job), false); // unchanged: no row, no log row, and a stored past fire time keeps its catch-up
            if (job is null)
            {
                job = new Job { Name = name, Kind = kind };
                db.Jobs.Add(job);
            }

            (job.Cron, job.ArgsJson) = (cron, argsJson);
            job.NextFireAt = job.Enabled ? Next(cron, s.Now) : null;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return (View(job), true);
        }, ct).ConfigureAwait(false);
        if (_host is not null && view.Item2)
            await _host.RescheduleAsync(view.Item1, ct).ConfigureAwait(false);
        return view.Item1;
    }

    public Task<IReadOnlyList<JobView>> ListAsync(CancellationToken ct)
    {
        return _reader.ReadAsync<SchedulingDbContext, IReadOnlyList<JobView>>(async (db, c) =>
            [.. (await db.Jobs.OrderBy(j => j.Name).ToListAsync(c).ConfigureAwait(false)).Select(View)], ct);
    }

    public Task<JobOutcome> RunNowAsync(string name, ChangeContext ctx, CancellationToken ct)
    {
        return RunAndRecordAsync(name, ctx, false, ct);
    }

    public bool IsRunning => _host is { IsRunning: true };

    /// <summary>The next fire time per trigger (null: never again); empty when stopped.</summary>
    internal Task<IReadOnlyList<DateTimeOffset?>> NextFireTimesAsync(CancellationToken ct)
    {
        return _host is null ? Task.FromResult<IReadOnlyList<DateTimeOffset?>>([]) : _host.NextFireTimesAsync(ct);
    }

    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*\z")]
    private static partial Regex Kebab();

    /// <summary>Upserts every seed whose kind has a runner; a job the user disabled stays disabled. Other seeds are skipped and listed.</summary>
    public async Task<SeedReport> SeedAsync(IReadOnlyList<JobSeed> seeds, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(seeds);
        var (upserted, disabled, skipped) = (new List<string>(), new List<string>(), new List<string>());
        foreach (var seed in seeds)
        {
            if (!_runners.ContainsKey(seed.Kind))
            {
                skipped.Add(seed.Name);
                continue;
            }

            var view = await UpsertAsync(seed.Name, seed.Kind, seed.Cron, seed.ArgsJson, ctx, ct).ConfigureAwait(false);
            (view.Enabled ? upserted : disabled).Add(seed.Name);
        }

        return new SeedReport(upserted, disabled, skipped);
    }

    /// <summary>
    /// Loads enabled jobs into Quartz and starts it; a missed job fires once, staggered (D69). The missed set is read before
    /// <paramref name="seeds"/> are applied, so seeding never cancels a catch-up. A job with no runner or a refused schedule is skipped and recorded.
    /// </summary>
    public async Task<SeedReport?> StartAsync(IReadOnlyList<JobSeed>? seeds, CancellationToken ct)
    {
        if (_host is not null)
            throw new InvalidOperationException("the scheduler runs already");
        var now = _time.GetUtcNow();
        var missedNames = (await ListAsync(ct).ConfigureAwait(false))
            .Where(j => j.Enabled && j.NextFireAt is { } n && n < now)
            .Select(j => j.Name).ToHashSet(StringComparer.Ordinal);
        var report = seeds is null ? null : await SeedAsync(seeds, ChangeContext.Hub, ct).ConfigureAwait(false);
        _host = await QuartzHost.StartAsync(this, _time, ct).ConfigureAwait(false);
        var missed = 0;
        foreach (var job in (await ListAsync(ct).ConfigureAwait(false)).Where(j => j.Enabled))
        {
            if (!_runners.ContainsKey(job.Kind))
            {
                await RecordAsync(job.Name, new JobOutcome(false, $"no runner of kind {job.Kind} is compiled in"), null,
                    ct).ConfigureAwait(false);
                continue;
            }

            TimeSpan? catchUp = null;
            if (missedNames.Contains(job.Name))
            {
                var delay = Stagger(missed++);
                var regular = Next(job.Cron, now);
                if (regular is null || regular > now + delay + HubJobsOptions.CatchUpMargin)
                    catchUp = delay;
            }

            try
            {
                await _host.ScheduleAsync(job, catchUp, ct).ConfigureAwait(false);
            }
            catch (SchedulerException ex)
            {
                await RecordAsync(job.Name, new JobOutcome(false, $"not scheduled: {ex.Message}"), null, ct)
                    .ConfigureAwait(false);
            }
        }

        return report;
    }

    public Task StartAsync(CancellationToken ct)
    {
        return StartAsync(null, ct);
    }

    /// <summary>Spreads missed jobs evenly over the stagger window.</summary>
    private TimeSpan Stagger(int index)
    {
        var span = _options.MaxStagger - _options.MinStagger;
        var step = TimeSpan.FromSeconds(5) < span ? TimeSpan.FromSeconds(5) : span;
        var offset = step > TimeSpan.Zero && span > TimeSpan.Zero
            ? TimeSpan.FromTicks(step.Ticks * index % (span.Ticks + 1))
            : TimeSpan.Zero;
        return _options.MinStagger + offset;
    }

    /// <summary>A runner that throws is a failed run.</summary>
    internal async Task<JobOutcome> RunAndRecordAsync(string name, ChangeContext ctx, bool scheduled,
        CancellationToken ct)
    {
        SemaphoreSlim gate;
        lock (_running)
        {
            if (!_running.TryGetValue(name, out gate!))
                _running[name] = gate = new SemaphoreSlim(1, 1);
        }

        // a manual and a scheduled run of one job never overlap; the later outcome is recorded
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await RunLockedAsync(name, ctx, scheduled, ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<JobOutcome> RunLockedAsync(string name, ChangeContext ctx, bool scheduled, CancellationToken ct)
    {
        var job = (await ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(j => j.Name == name)
                  ?? throw new NotFoundException($"job {name} does not exist");
        if (scheduled && !job.Enabled)
            return new JobOutcome(true, "disabled: not run");
        if (!_runners.TryGetValue(job.Kind, out var runner))
            throw new RefusedException($"no runner of kind {job.Kind} is compiled in");
        var args = await _reader.ReadAsync<SchedulingDbContext, string?>(async (db, c) =>
                await db.Jobs.Where(j => j.Name == name).Select(j => j.ArgsJson).SingleAsync(c).ConfigureAwait(false),
            ct)
            .ConfigureAwait(false);
        JobOutcome outcome;
        try
        {
            outcome = await runner.RunAsync(args, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // a runner's failure is the job's outcome, recorded; the scheduler keeps going
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            outcome = new JobOutcome(false, ex.Message);
        }

        await RecordAsync(name, outcome, ctx, ct).ConfigureAwait(false);
        return outcome;
    }

    private Task RecordAsync(string name, JobOutcome outcome, ChangeContext? ctx, CancellationToken ct)
    {
        return _writer.WriteAsync(ctx ?? ChangeContext.Hub, async (s, c) =>
        {
            var db = s.Db<SchedulingDbContext>();
            var row = await db.Jobs.SingleAsync(j => j.Name == name, c).ConfigureAwait(false);
            row.LastRunAt = s.Now;
            row.LastOutcome = outcome.Ok ? "ok" : $"failed: {outcome.Detail}";
            row.NextFireAt = row.Enabled ? Next(row.Cron, s.Now) : null;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct);
    }

    private void Validate(string name, string kind, string cron)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 60 || !Kebab().IsMatch(name))
            throw new RefusedException($"job name '{name}' must be lower-kebab, at most 60 characters");
        if (!_runners.ContainsKey(kind ?? ""))
            throw new RefusedException(
                $"no runner of kind '{kind}' is compiled in; known: {string.Join(", ", _runners.Keys.Order(StringComparer.Ordinal))}");
        if (string.IsNullOrWhiteSpace(cron) || !CronExpression.IsValidExpression(cron))
            throw new RefusedException(
                $"'{cron}' is not a Quartz cron expression (seconds minutes hours day-of-month month day-of-week [year])");
        if (Next(cron, _time.GetUtcNow()) is null)
            throw new RefusedException($"'{cron}' never fires again");
    }

    /// <summary>In the machine's time zone; null for a cron that never fires again.</summary>
    internal static DateTimeOffset? Next(string cron, DateTimeOffset after)
    {
        return new CronExpression(cron) { TimeZone = TimeZoneInfo.Local }.GetNextValidTimeAfter(after);
    }

    private static JobView View(Job j)
    {
        return new JobView(j.Name, j.Kind, j.Cron, j.Enabled, j.LastRunAt, j.LastOutcome, j.NextFireAt);
    }
}