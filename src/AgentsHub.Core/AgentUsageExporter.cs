using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AgentsHub.Core.Graphql;

namespace AgentsHub.Core;

/// <summary>
///     The agent usage snapshot and its exporter, from the machine config: <c>AgentUsage:Snapshot</c> (a file in a
///     directory of its own), <c>AgentUsage:Exporter</c> (the node script a refresh runs) and <c>AgentUsage:Task</c>.
///     Each is off when unset; nothing falls back to a path under a user profile, because the installed service runs as
///     its own account.
/// </summary>
public sealed record AgentUsageOptions(string? Snapshot, string? Exporter)
{
    public TimeSpan Cap { get; init; } = TimeSpan.FromSeconds(60);

    public TimeSpan StaleAfter { get; init; } = TimeSpan.FromHours(1);

    /// <summary>
    ///     The owner's scheduled task that runs the exporter. When set, a refresh starts it instead of node: the exporter
    ///     reads files the hub's account may not.
    /// </summary>
    public string? ExportTask { get; init; }

    public static AgentUsageOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var usage = configuration.GetSection("AgentUsage");
        return new AgentUsageOptions(Value(usage["Snapshot"]), Value(usage["Exporter"]))
        {
            ExportTask = string.IsNullOrWhiteSpace(usage["Task"]) ? null : usage["Task"]!.Trim()
        };
    }

    private static string? Value(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(value));
    }
}

/// <summary>
///     Reads the one snapshot file the external exporter writes and never learns the sources' formats. A refresh runs
///     the exporter, or starts <see cref="AgentUsageOptions.ExportTask" /> and waits, at most
///     <see cref="AgentUsageOptions.Cap" />; past it the process tree is killed and the previous snapshot stays. A
///     refresh during a run shares it. Exit 0 and 1 count as written when the file changed; else it is the refresh's
///     error. <paramref name="startTask" /> returns null when the task started, <paramref name="queryTask" /> the
///     <c>schtasks /Query</c> CSV; unset, both use schtasks.
/// </summary>
public sealed partial class AgentUsageExporter(
    AgentUsageOptions options,
    TimeProvider time,
    ILogger<AgentUsageExporter>? log = null,
    Func<string, CancellationToken, Task<string?>>? startTask = null,
    Func<string, CancellationToken, Task<string?>>? queryTask = null)
{
    /// <summary>A snapshot larger than this is unreadable, never read.</summary>
    public const long MaxSnapshotBytes = 50L * 1024 * 1024;

    private const string NotOpened = "the hub could not open the file";

    private const string NoAccess = "the hub's account may not read the file";

    private const string NullRoot = "the file holds null, not a snapshot";

    private const string NullItem = "a list in the snapshot holds a null";

    private const string TooLarge = "the snapshot is larger than 50 MB and was not read";

    private const string NoSnapshot = "no snapshot is configured (AgentUsage:Snapshot): agent usage is off";

    private const string NoExporter =
        "no exporter is configured (AgentUsage:Exporter or AgentUsage:Task): the snapshot is not refreshed";

    /// <summary>The period a read without one covers: the last 7 days.</summary>
    public static readonly TimeSpan DefaultPeriod = TimeSpan.FromDays(7);

    /// <summary>How long a killed exporter's tree is given to close its pipes.</summary>
    private static readonly TimeSpan KillWait = TimeSpan.FromSeconds(5);

    /// <summary>How far ahead of now a snapshot's <c>generated</c> may be (clock skew) before it is stale.</summary>
    private static readonly TimeSpan FutureSkew = TimeSpan.FromMinutes(5);

    /// <summary>How often a started export task's snapshot is looked at.</summary>
    private static readonly TimeSpan TaskPoll = TimeSpan.FromMilliseconds(250);

    /// <summary>Bound for asking Task Scheduler about a task that wrote nothing within the cap.</summary>
    private static readonly TimeSpan QueryWait = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };

    private readonly Lock _gate = new();
    private int _joined;
    private Parsed? _parsed;
    private Task<string?>? _run;

    public AgentUsageOptions Options => options;

    /// <summary>Refreshes that joined a run in flight; lets a test see that a second press is in.</summary>
    internal int Joined => Volatile.Read(ref _joined);

    /// <summary>
    ///     The snapshot with its runs in [<paramref name="from" />, <paramref name="to" />) (unset: the last
    ///     <see cref="DefaultPeriod" />): <c>missing</c>, <c>unreadable</c> or <c>stale</c> (also when generated more than
    ///     <see cref="FutureSkew" /> ahead). A parse is kept until the file's time or length changes. Never throws for the
    ///     file, and its error never names a path.
    /// </summary>
    public async Task<AgentUsage> ReadAsync(DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var start = from ?? now - DefaultPeriod;
        if (options.Snapshot is not { } path)
            return Empty(AgentUsageState.Missing, null);
        Snapshot? snapshot;
        try
        {
            // shared for write and delete: the exporter's rename over the file never fails on a read
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 4096, true);
            await using (stream.ConfigureAwait(false))
            {
                var modified = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
                var length = stream.Length;
                string? error = null;
                if (Volatile.Read(ref _parsed) is { } parsed && parsed.Modified == modified && parsed.Length == length)
                {
                    (snapshot, error) = (parsed.Snapshot, parsed.Error);
                }
                else if (length > MaxSnapshotBytes)
                {
                    return Empty(AgentUsageState.Unreadable, TooLarge);
                }
                else
                {
                    snapshot = await JsonSerializer.DeserializeAsync<Snapshot>(stream, Json, ct).ConfigureAwait(false);
                    if (snapshot is null || HoldsNull(snapshot))
                    {
                        error = snapshot is null ? NullRoot : NullItem;
                        if (log is not null)
                            LogUnreadable(log, error, null);
                        snapshot = null;
                    }

                    Volatile.Write(ref _parsed, new Parsed(modified, length, snapshot, error));
                }

                if (snapshot is null)
                    return Empty(AgentUsageState.Unreadable, error);
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Empty(AgentUsageState.Missing, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException
                                       or NotSupportedException)
        {
            if (log is not null)
                LogUnreadable(log, ex.GetType().Name, ex);
            return Empty(AgentUsageState.Unreadable, Why(ex));
        }

        var ahead = snapshot.Generated - now > FutureSkew;
        var age = (long)Math.Max(0, Math.Floor((now - snapshot.Generated).TotalSeconds));
        return new AgentUsage(
            ahead || age > options.StaleAfter.TotalSeconds ? AgentUsageState.Stale : AgentUsageState.Ok,
            snapshot.Generated, age, null,
            snapshot.Sources ?? [],
            [
                .. (snapshot.Runs ?? []).Where(r => r.Ts is null || (r.Ts >= start && (to is null || r.Ts < to)))
                .OrderBy(r => r.Ts is null).ThenBy(r => r.Ts)
            ],
            snapshot.Quotas ?? [], snapshot.Credits ?? [], snapshot.Down ?? []);
    }

    /// <summary>A null element in a list: the serializer lets it through, the schema's lists are of non-null items.</summary>
    private static bool HoldsNull(Snapshot snapshot)
    {
        return HoldsNull(snapshot.Sources) || HoldsNull(snapshot.Runs) || HoldsNull(snapshot.Quotas) ||
               HoldsNull(snapshot.Credits) || HoldsNull(snapshot.Down);
    }

    private static bool HoldsNull<T>(IReadOnlyList<T>? list) where T : class
    {
        return list is not null && list.Any(item => item is null);
    }

    /// <summary>Why the file was not read: line and byte only, never the JSON path or the file path.</summary>
    private static string Why(Exception ex)
    {
        return ex switch
        {
            JsonException json => string.Create(CultureInfo.InvariantCulture,
                $"the JSON breaks or does not fit the snapshot's shape at line {(json.LineNumber ?? 0) + 1}, byte {json.BytePositionInLine ?? 0}"),
            UnauthorizedAccessException => NoAccess,
            _ => NotOpened
        };
    }

    private static AgentUsage Empty(AgentUsageState state, string? error)
    {
        return new AgentUsage(state, null, null, error, [], [], [], [], []);
    }

    /// <summary>
    ///     Runs the exporter or joins the run in flight: null when it wrote the snapshot. A caller that stops waiting leaves
    ///     the run going, bounded by the cap.
    /// </summary>
    public Task<string?> RefreshAsync()
    {
        lock (_gate)
        {
            if (_run is { IsCompleted: false } run)
            {
                _joined++;
                return run;
            }

            return _run = Task.Run(ExportAsync);
        }
    }

    private async Task<string?> ExportAsync()
    {
        var error = (options.Snapshot, options.ExportTask, options.Exporter) switch
        {
            (null, _, _) => NoSnapshot,
            (_, { } task, _) => await RunTaskAsync(task).ConfigureAwait(false),
            (_, null, { } exporter) => await RunExporterAsync(exporter).ConfigureAwait(false),
            _ => NoExporter
        };
        if (error is not null && log is not null)
            LogFailed(log, error);
        return error;
    }

    /// <summary>
    ///     Starts the export task and waits for its snapshot: null when the file changed within the cap. Task Scheduler does
    ///     not start a running task twice; that run's write counts.
    /// </summary>
    private async Task<string?> RunTaskAsync(string task)
    {
        var before = Identity();
        using var cap = new CancellationTokenSource(options.Cap, time);
        string? refusal;
        try
        {
            refusal = await (startTask ?? StartScheduledTaskAsync)(task, cap.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cap.IsCancellationRequested)
        {
            refusal = string.Create(CultureInfo.InvariantCulture,
                $"Task Scheduler did not answer within {options.Cap.TotalSeconds:0} s");
        }

        if (refusal is not null)
            return $"the export task {task} could not be started: {refusal}";
        try
        {
            while (Identity() == before)
                await Task.Delay(TaskPoll, time, cap.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            var timedOut = string.Create(CultureInfo.InvariantCulture,
                $"the export task did not write a new snapshot within {options.Cap.TotalSeconds:0} s");
            return await TaskStateAsync(task).ConfigureAwait(false) is { } state
                ? $"{timedOut}; Task Scheduler says: {state}"
                : timedOut;
        }

        return null;
    }

    /// <summary>The task's status, logon mode, last run and result; null when Task Scheduler does not answer with its CSV.</summary>
    private async Task<string?> TaskStateAsync(string task)
    {
        using var wait = new CancellationTokenSource(QueryWait, time);
        string? csv;
        try
        {
            csv = await (queryTask ?? QueryScheduledTaskAsync)(task, wait.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException
                                       or Win32Exception)
        {
            return null;
        }

        return csv is null ? null : DescribeTaskState(csv);
    }

    /// <summary>
    ///     Reads the first trigger row of <c>schtasks /Query /V /FO CSV</c> by position (the header is localized): 3 status,
    ///     4 logon mode, 5 last run time, 6 last result.
    /// </summary>
    private static string? DescribeTaskState(string csv)
    {
        var rows = csv.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(2).Select(CsvFields).ToList();
        if (rows.Count < 2 || rows[1].Count < 7)
            return null;
        var row = rows[1];
        return $"status {row[3]}, logon mode {row[4]}, last run {row[5]}, last result {row[6]}{ResultMeaning(row[6])}";
    }

    private static string ResultMeaning(string value)
    {
        uint code;
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!uint.TryParse(value.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                return "";
        }
        else if (long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) &&
                 number is >= int.MinValue and <= uint.MaxValue)
        {
            code = unchecked((uint)number);
        }
        else
        {
            return "";
        }

        var meaning = code switch
        {
            0x41301 => ": the task is still running - a refresh right after a run waits for it",
            0x41303 => ": the task has not run yet",
            0x8004131F => ": an instance of the task was already running",
            0x800710E0 => ": Task Scheduler refused to run it - the task runs only while the owner is logged on",
            _ => ""
        };
        return string.Create(CultureInfo.InvariantCulture, $" (0x{code:X}{meaning})");
    }

    private static List<string> CsvFields(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c != '"')
                    field.Append(c);
                else if (i + 1 < line.Length && line[i + 1] == '"')
                    field.Append(line[++i]);
                else
                    quoted = false;
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }

        fields.Add(field.ToString());
        return fields;
    }

    /// <summary><c>schtasks /Query</c> from the system directory, without a window; null when it could not run or failed. Reads only.</summary>
    private async Task<string?> QueryScheduledTaskAsync(string task, CancellationToken ct)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in (string[])["/Query", "/TN", task, "/V", "/FO", "CSV"])
            start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return null;
        }

        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // its pipes close with it: the reads end before the process is disposed
            await KillAsync(process).ConfigureAwait(false);
            return null;
        }

        await errors.ConfigureAwait(false);
        return process.ExitCode == 0 ? await output.ConfigureAwait(false) : null;
    }

    /// <summary><c>schtasks /Run</c>: null when Task Scheduler took it, else its first line. The task runs as its own principal, never as the hub.</summary>
    private async Task<string?> StartScheduledTaskAsync(string task, CancellationToken ct)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("/Run");
        start.ArgumentList.Add("/TN");
        start.ArgumentList.Add(task);
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return $"schtasks could not be started: {ex.Message}";
        }

        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // its pipes close with it: the reads end before the process is disposed
            await KillAsync(process).ConfigureAwait(false);
            throw;
        }

        if (process.ExitCode == 0)
            return null;
        var said = FirstLine(await errors.ConfigureAwait(false)) ?? FirstLine(await output.ConfigureAwait(false));
        return string.Create(CultureInfo.InvariantCulture,
            $"schtasks exited {process.ExitCode}: {said ?? "nothing on stderr"}");
    }

    /// <summary>The first non-blank line, without schtasks' <c>ERROR: </c>; null when there is none.</summary>
    private static string? FirstLine(string text)
    {
        const string prefix = "ERROR: ";
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        return line is not null && line.StartsWith(prefix, StringComparison.Ordinal) ? line[prefix.Length..] : line;
    }

    private async Task<string?> RunExporterAsync(string exporter)
    {
        var start = new ProcessStartInfo("node")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(exporter);
        using var process = new Process { StartInfo = start };
        string? firstError = null, lastError = null;
        process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data))
                return;
            Interlocked.CompareExchange(ref firstError, e.Data.Trim(), null);
            Volatile.Write(ref lastError, e.Data.Trim());
        };
        // read and dropped: an exporter that writes to stdout never blocks on a full pipe
        process.OutputDataReceived += (_, _) => { };
        var before = Identity();
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return $"node could not be started: {ex.Message}";
        }

        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // an exporter that ended at once has closed the pipe already: its exit says how it went
        }

        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        using var cap = new CancellationTokenSource(options.Cap, time);
        try
        {
            await process.WaitForExitAsync(cap.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await KillAsync(process).ConfigureAwait(false);
            return string.Create(CultureInfo.InvariantCulture,
                $"the exporter ran longer than {options.Cap.TotalSeconds:0} s and was stopped; the snapshot is the previous one");
        }

        if (process.ExitCode is not (0 or 1))
            return string.Create(CultureInfo.InvariantCulture,
                $"the exporter exited {process.ExitCode}: {Volatile.Read(ref lastError) ?? "nothing on stderr"}");
        // node also exits 1 on its own crash: a written snapshot is a changed file
        return Identity() != before
            ? null
            : string.Create(CultureInfo.InvariantCulture,
                $"the exporter exited {process.ExitCode} but wrote no snapshot: {Volatile.Read(ref firstError) ?? "nothing on stderr"}");
    }

    /// <summary>The snapshot file's modified time and length, null without one.</summary>
    private (DateTime Modified, long Length)? Identity()
    {
        if (options.Snapshot is not { } path)
            return null;
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task KillAsync(Process process)
    {
        try
        {
            process.Kill(true);
            using var wait = new CancellationTokenSource(KillWait, time);
            await process.WaitForExitAsync(wait.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or OperationCanceledException)
        {
            if (log is not null)
                LogNotKilled(log, ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "agent usage refresh: {Reason}")]
    static partial void LogFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "agent usage: the snapshot could not be read: {Reason}")]
    static partial void LogUnreadable(ILogger logger, string reason, Exception? exception);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "agent usage refresh: the exporter's tree was not killed: {Reason}")]
    static partial void LogNotKilled(ILogger logger, string reason);

    /// <summary>A parse of the snapshot file at its modified time and length: null when it was not the snapshot's shape.</summary>
    private sealed record Parsed(DateTime Modified, long Length, Snapshot? Snapshot, string? Error);

    /// <summary>The snapshot file's shape; unknown fields are ignored, a missing or null required one makes it unreadable.</summary>
    private sealed record Snapshot(
        DateTimeOffset Generated,
        IReadOnlyList<AgentUsageSource>? Sources = null,
        IReadOnlyList<AgentUsageRun>? Runs = null,
        IReadOnlyList<AgentUsageQuota>? Quotas = null,
        IReadOnlyList<AgentUsageCredit>? Credits = null,
        IReadOnlyList<AgentUsageDown>? Down = null);
}