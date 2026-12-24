using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using AgentsHub.Sessions;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Data.Sqlite;
using SQLitePCL;
using Wire = AgentsHub.Contracts;

namespace AgentsHub.Core.Queue;

/// <summary>The outcome of one replay run.</summary>
/// <param name="Duplicate">
///     Lines whose idempotency key had already committed (a direct call that did land, or an earlier
///     run).
/// </param>
/// <param name="Rejected">
///     Lines that failed validation or kept failing; they went to the
///     <c>&lt;yyyyMMdd&gt;.rejected.jsonl</c> side file.
/// </param>
public sealed record ReplayReport(int Applied, int Duplicate, int Rejected, int FilesDeleted);

/// <summary>Where the offline queue lives (config <c>Hub:QueueDir</c>); null turns replay off.</summary>
public sealed record QueueOptions(string? Directory);

/// <summary>
///     Replays the CLI's offline queue through the rpc handlers, each line with its own idempotency key, so a line
///     applied before is not applied again.
/// </summary>
/// <remarks>
///     A run claims each <c>&lt;yyyyMMdd&gt;.jsonl</c> by renaming it, so an appender writes into the old file or a new
///     one and no line is lost; files a crashed run left claimed go first. One run at a time.
///     <para>
///         A line that fails validation is set aside. Any other failure stops the run and keeps the file, preserving
///         order: a hub fault (<see cref="IsHubFault" />) for as long as it lasts, a line's failure until it has stopped
///         <see cref="MaxLineFailures" /> runs, after which the line is set aside.
///     </para>
/// </remarks>
public sealed partial class QueueReplayer
{
    private const int SharingViolation = 32;
    private const int LockViolation = 33;

    /// <summary>The run in which a line that keeps failing is set aside.</summary>
    private const int MaxLineFailures = 3;

    private const string AttemptsSuffix = ".attempts.json";
    private const string ErrorField = "error";
    private const string LineField = "line";
    private static readonly TimeSpan ClaimWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ClaimRetry = TimeSpan.FromMilliseconds(20);

    private readonly string? _dir;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, Func<IMessage, ServerCallContext, Task<IMessage>>> _handlers;
    private readonly ILogger<QueueReplayer> _log;
    private readonly HubReader _reader;
    private readonly ISessionService _sessions;
    private readonly TimeProvider _time;

    /// <param name="memory">The <c>HubMemory</c> handlers of queued fact writes; none: such lines fail as unknown writes.</param>
    public QueueReplayer(QueueOptions options, IUbtService ubt, ISessionService sessions, HubReader reader,
        TimeProvider time, ILogger<QueueReplayer> log,
        MemoryGrpcService? memory = null)
    {
        _dir = options.Directory;
        _sessions = sessions;
        _reader = reader;
        _time = time;
        _log = log;
        var hub = new HubGrpcService(ubt, sessions, this);
        _handlers = new Dictionary<string, Func<IMessage, ServerCallContext, Task<IMessage>>>(StringComparer.Ordinal)
        {
            ["Add"] = async (m, c) => await hub.Add((Wire.AddRequest)m, c).ConfigureAwait(false),
            ["Update"] = async (m, c) => await hub.Update((Wire.UpdateRequest)m, c).ConfigureAwait(false),
            ["SetStatus"] = async (m, c) => await hub.SetStatus((Wire.SetStatusRequest)m, c).ConfigureAwait(false),
            ["Claim"] = async (m, c) => await hub.Claim((Wire.ClaimRequest)m, c).ConfigureAwait(false),
            ["Release"] = async (m, c) => await hub.Release((Wire.ReleaseRequest)m, c).ConfigureAwait(false),
            ["Note"] = async (m, c) => await hub.Note((Wire.NoteRequest)m, c).ConfigureAwait(false),
            ["Label"] = async (m, c) => await hub.Label((Wire.LabelRequest)m, c).ConfigureAwait(false),
            ["Link"] = async (m, c) => await hub.Link((Wire.LinkRequest)m, c).ConfigureAwait(false),
            ["Unlink"] = async (m, c) => await hub.Unlink((Wire.UnlinkRequest)m, c).ConfigureAwait(false),
            ["RepairBlocked"] = async (m, c) =>
                await hub.RepairBlocked((Wire.RepairBlockedRequest)m, c).ConfigureAwait(false),
            ["ProjectAdd"] = async (m, c) => await hub.ProjectAdd((Wire.ProjectAddRequest)m, c).ConfigureAwait(false),
            ["RepoAdd"] = async (m, c) => await hub.RepoAdd((Wire.RepoAddRequest)m, c).ConfigureAwait(false)
        };
        if (memory is not null)
        {
            _handlers["FactAdd"] = async (m, c) =>
                await memory.FactAdd((Wire.FactAddRequest)m, c).ConfigureAwait(false);
            _handlers["FactUpdate"] = async (m, c) =>
                await memory.FactUpdate((Wire.FactUpdateRequest)m, c).ConfigureAwait(false);
            _handlers["FactRetire"] = async (m, c) =>
                await memory.FactRetire((Wire.FactRetireRequest)m, c).ConfigureAwait(false);
        }
    }

    /// <summary>Test hook: runs after the claim, before any line is read.</summary>
    internal Func<CancellationToken, Task>? AfterClaim { get; set; }

    /// <summary>Test hook: runs for each decoded line before its handler.</summary>
    internal Func<Wire.QueuedWrite, Task>? BeforeApply { get; set; }

    /// <summary>True when a queue file waits: one not claimed yet or one a run left claimed.</summary>
    public bool HasWork()
    {
        return _dir is not null && Directory.Exists(_dir) && !IsLink(_dir) &&
               Directory.EnumerateFiles(_dir).Any(f => IsPending(f) && !IsLink(f));
    }

    /// <exception cref="IOException">
    ///     A file could not be claimed, read or deleted; the run stopped and the file stays for the
    ///     next run.
    /// </exception>
    public async Task<ReplayReport> ReplayAsync(CancellationToken ct)
    {
        if (_dir is null || !Directory.Exists(_dir))
            return new ReplayReport(0, 0, 0, 0);
        if (!NotALink(_dir))
            return new ReplayReport(0, 0, 0, 0);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var files = Directory.GetFiles(_dir, "*" + Wire.QueuedWrite.ClaimedSuffix).Where(NotALink)
                .Order(StringComparer.Ordinal).ToList();
            foreach (var pending in Directory.GetFiles(_dir)
                         .Where(f => Wire.QueuedWrite.IsQueueFile(Path.GetFileName(f)) && NotALink(f))
                         .Order(StringComparer.Ordinal))
                files.Add(Claim(pending));
            if (AfterClaim is { } hook)
                await hook(ct).ConfigureAwait(false);
            var counts = new Counts();
            foreach (var file in files)
                await ReplayFileAsync(file, counts, ct).ConfigureAwait(false);
            var report = new ReplayReport(counts.Applied, counts.Duplicate, counts.Rejected, counts.FilesDeleted);
            if (files.Count > 0)
                LogReplayed(_log, report.Applied, report.Duplicate, report.Rejected, report.FilesDeleted);
            return report;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    ///     True for a reparse point. The queue directory belongs to the agents' user, who can plant a link to a file only the
    ///     hub may open; such an entry is never read, written, renamed or deleted.
    /// </summary>
    private static bool IsLink(string path)
    {
        var attributes = new FileInfo(path).Attributes;
        return (int)attributes != -1 && attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    private bool NotALink(string path)
    {
        if (!IsLink(path))
            return true;
        LogLinkSkipped(_log, path);
        return false;
    }

    private static bool IsPending(string path)
    {
        return Wire.QueuedWrite.IsQueueFile(Path.GetFileName(path)) ||
               path.EndsWith(Wire.QueuedWrite.ClaimedSuffix, StringComparison.OrdinalIgnoreCase);
    }

    private string Claim(string path)
    {
        var date = Path.GetFileName(path)[..8];
        var claimed = Path.Combine(_dir!, $"{date}.{NewUlid(_time.GetUtcNow())}{Wire.QueuedWrite.ClaimedSuffix}");
        File.Move(path, claimed);
        return claimed;
    }

    private async Task ReplayFileAsync(string path, Counts counts, CancellationToken ct)
    {
        var rejected = Path.Combine(_dir!, Path.GetFileName(path)[..8] + ".rejected.jsonl");
        // the side files are read and written too: with one of them a link, the claimed file waits untouched
        if (!NotALink(rejected) || !NotALink(path + AttemptsSuffix))
            return;
        var text = await ReadExclusiveAsync(path, ct).ConfigureAwait(false);
        // a run that died before deleting the file set some of its lines aside already
        var setAside = await RejectedLinesAsync(rejected, ct).ConfigureAwait(false);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
                continue;
            try
            {
                if (await ApplyAsync(line, ct).ConfigureAwait(false))
                    counts.Duplicate++;
                else
                    counts.Applied++;
            }
            catch (Exception ex) when (IsRefusal(ex))
            {
                LogRejected(_log, Path.GetFileName(path), ex.Message);
                if (setAside.Add(line))
                    await File.AppendAllTextAsync(rejected, RejectedLine(line, ex.Message), ct).ConfigureAwait(false);
                counts.Rejected++;
            }
            catch (Exception ex) when (!IsHubFault(ex))
            {
                var key = LineKey(line);
                var failures = await CountFailureAsync(path, key, ct).ConfigureAwait(false);
                LogLineFailed(_log, Path.GetFileName(path), key, ex.GetType().Name, failures, MaxLineFailures);
                if (failures < MaxLineFailures)
                    throw;
                if (setAside.Add(line))
                    await File.AppendAllTextAsync(rejected, RejectedLine(line, $"{ex.GetType().Name}: {ex.Message}"),
                        ct).ConfigureAwait(false);
                counts.Rejected++;
            }
        }

        File.Delete(path + AttemptsSuffix);
        File.Delete(path);
        counts.FilesDeleted++;
    }

    /// <summary>
    ///     Adds one failed run to the line's count beside the claimed file and returns the count. A file that cannot be read
    ///     counts from nothing: the line only gets more runs.
    /// </summary>
    private async Task<int> CountFailureAsync(string claimed, string key, CancellationToken ct)
    {
        var file = claimed + AttemptsSuffix;
        var attempts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (File.Exists(file))
            try
            {
                attempts = JsonSerializer.Deserialize<Dictionary<string, int>>(await File.ReadAllTextAsync(file, ct)
                    .ConfigureAwait(false)) ?? attempts;
            }
            catch (JsonException ex)
            {
                LogTornEntry(_log, Path.GetFileName(file), ex.Message);
            }

        var failures = attempts[key] = attempts.GetValueOrDefault(key) + 1;
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(attempts), ct).ConfigureAwait(false);
        return failures;
    }

    /// <summary>The line's idempotency key; the SHA-256 of a line that has none to read.</summary>
    internal static string LineKey(string line)
    {
        try
        {
            return Wire.QueuedWrite.Decode(line).Key;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // whatever the decode throws, the failure being counted is the line's: it must not be replaced by this one
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(line)));
        }
    }

    /// <summary>
    ///     Applies one line through its rpc's handler with the line's key; an add with a placeholder then records the
    ///     mapping.
    /// </summary>
    /// <returns>True when the key had committed before (the handler returned the first result without writing).</returns>
    private async Task<bool> ApplyAsync(string line, CancellationToken ct)
    {
        var w = Wire.QueuedWrite.Decode(line);
        if (!_handlers.TryGetValue(w.Rpc, out var handle))
            throw new FormatException($"{w.Rpc} is not a write the queue replays");
        if (w.Placeholder is { } p && (w.Rpc != "Add" || !TaskRef.Parse(p).IsPlaceholder))
            throw new FormatException($"placeholder {p} on {w.Rpc}: only an add carries one, of the form KEY-?abc123");
        var envelope = w.Envelope.Clone();
        envelope.IdempotencyKey = w.Key;
        var request = w.Payload;
        (request.Descriptor.FindFieldByName("envelope") ?? throw new FormatException($"{w.Rpc} takes no envelope"))
            .Accessor.SetValue(request, envelope);
        if (BeforeApply is { } hook)
            await hook(w).ConfigureAwait(false);
        var known = await _reader.HasIdempotencyKeyAsync(w.Key, ct).ConfigureAwait(false);
        var reply = await handle(request, new ReplayCallContext(w.Rpc, ct) { FromQueue = true }).ConfigureAwait(false);
        if (w.Placeholder is { } placeholder)
            await _sessions.MapPlaceholderAsync(placeholder, ((Wire.AddReply)reply).Task.Id,
                envelope.Session.Length > 0 ? envelope.Session : null,
                HubGrpcService.Context(envelope) with { IdempotencyKey = null }, ct).ConfigureAwait(false);
        return known;
    }

    /// <summary>The content of a claimed file once no appender holds it any more; waits up to <see cref="ClaimWait" />.</summary>
    private async Task<string> ReadExclusiveAsync(string path, CancellationToken ct)
    {
        var deadline = _time.GetUtcNow() + ClaimWait;
        while (true)
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
            }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is SharingViolation or LockViolation &&
                                         _time.GetUtcNow() < deadline)
            {
                await Task.Delay(ClaimRetry, _time, ct).ConfigureAwait(false);
            }
    }

    /// <summary>
    ///     A line's own fault: it is set aside and the run goes on. A write this hub does not serve counts, or it would hold
    ///     every line behind it.
    /// </summary>
    private static bool IsRefusal(Exception ex)
    {
        return ex is FormatException or RefusedException or NotFoundException or ConcurrencyConflictException
            or LinkCycleException or ArgumentException
            or RpcException { StatusCode: StatusCode.Unimplemented };
    }

    /// <summary>The hub's own trouble anywhere in the exception chain: no line is to blame, so none is counted or set aside.</summary>
    private static bool IsHubFault(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is OperationCanceledException or IOException or UnauthorizedAccessException or ObjectDisposedException
                or ChannelClosedException
                or TimeoutException
                or SqliteException
                {
                    SqliteErrorCode: raw.SQLITE_BUSY or raw.SQLITE_LOCKED or raw.SQLITE_NOMEM or raw.SQLITE_READONLY
                    or raw.SQLITE_IOERR or raw.SQLITE_CORRUPT or raw.SQLITE_FULL or raw.SQLITE_CANTOPEN
                    or raw.SQLITE_NOTADB
                }
                or RpcException
                {
                    StatusCode: StatusCode.Unavailable or StatusCode.Cancelled or StatusCode.DeadlineExceeded
                })
                return true;
        return false;
    }

    private static string RejectedLine(string line, string error)
    {
        return JsonSerializer.Serialize(new Dictionary<string, string> { [ErrorField] = error, [LineField] = line }) +
               "\n";
    }

    /// <summary>The queue lines a side file already holds; a line of it that is not a <see cref="RejectedLine" /> is skipped.</summary>
    private async Task<HashSet<string>> RejectedLinesAsync(string path, CancellationToken ct)
    {
        var lines = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(path))
            return lines;
        foreach (var entry in await File.ReadAllLinesAsync(path, ct).ConfigureAwait(false))
            try
            {
                if (JsonSerializer.Deserialize<Dictionary<string, string>>(entry)?.GetValueOrDefault(LineField) is
                    { } line)
                    lines.Add(line);
            }
            catch (JsonException ex)
            {
                // a torn last entry of a crashed append: its line is set aside again
                LogTornEntry(_log, Path.GetFileName(path), ex.Message);
            }

        return lines;
    }

    /// <summary>
    ///     A ULID: 48 bits of unix milliseconds and 80 random bits in Crockford base32, so claimed names sort by claim
    ///     time.
    /// </summary>
    private static string NewUlid(DateTimeOffset now)
    {
        const string alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteInt64BigEndian(bytes, now.ToUnixTimeMilliseconds() << 16);
        RandomNumberGenerator.Fill(bytes[6..]);
        var value = BinaryPrimitives.ReadUInt128BigEndian(bytes);
        Span<char> chars = stackalloc char[26];
        for (var i = chars.Length - 1; i >= 0; i--)
        {
            chars[i] = alphabet[(int)(value & 31)];
            value >>= 5;
        }

        return new string(chars);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message =
            "queue replayed: {Applied} applied, {Duplicate} duplicate, {Rejected} rejected, {FilesDeleted} files deleted")]
    static partial void LogReplayed(ILogger log, int applied, int duplicate, int rejected, int filesDeleted);

    [LoggerMessage(Level = LogLevel.Warning, Message = "queue line of {File} rejected: {Error}")]
    static partial void LogRejected(ILogger log, string file, string error);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "queue line {Key} of {File} failed with {Exception}, run {Failures} of {Max}")]
    static partial void LogLineFailed(ILogger log, string file, string key, string exception, int failures, int max);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "queue entry {Path} is a link or reparse point: skipped, not replayed")]
    static partial void LogLinkSkipped(ILogger log, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "unreadable entry in {File} ignored: {Error}")]
    static partial void LogTornEntry(ILogger log, string file, string error);

    private sealed class Counts
    {
        public int Applied;
        public int Duplicate;
        public int FilesDeleted;
        public int Rejected;
    }
}