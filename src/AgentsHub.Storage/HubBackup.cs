using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Storage;

/// <summary>
///     One backup run. <paramref name="Path" /> is the copy: <c>hub-&lt;stamp&gt;Z.db</c> when verified, else the same
///     name with <c>.bad</c>. <paramref name="Problems" /> name tables, ids and counts, never row content.
/// </summary>
public sealed record BackupResult(
    string Path,
    long Bytes,
    TimeSpan Took,
    bool Verified,
    IReadOnlyList<string> Problems);

/// <summary>A copy in a backup directory; <paramref name="At" /> is the instant in its name.</summary>
public sealed record BackupCopy(string Path, DateTimeOffset At, bool Verified);

/// <summary>
///     Verified online copies of the hub database. A file named <c>hub-&lt;yyyyMMdd-HHmmss&gt;Z.db</c> has passed its
///     verification: a copy carries that name only after the checks, and <c>.bad</c> when one failed.
/// </summary>
public static partial class HubBackup
{
    /// <summary>Verified copies kept; older ones are deleted after each run.</summary>
    public const int KeepVerified = 14;

    /// <summary>Failed copies kept for inspection.</summary>
    public const int KeepBad = 3;

    private const string BadSuffix = ".bad";
    private const string TempSuffix = ".tmp";
    private const string Stamp = "yyyyMMdd-HHmmss";
    private const int MaxProblems = 20;

    /// <summary>
    ///     Copies <paramref name="source" /> into <paramref name="backupDir" /> with the SQLite backup API from a read
    ///     connection (the writer is not blocked), verifies the copy and applies the retention. Row counts are taken and pages
    ///     copied inside one read transaction. The copy is verified read-only: <c>PRAGMA integrity_check</c>, every table's
    ///     row count against the snapshot's, and <see cref="LogVerifier" /> over <paramref name="loggedTables" /> (log entity
    ///     name to table name). One run at a time per directory.
    /// </summary>
    /// <exception cref="SqliteException">The source cannot be read or the copy cannot be written; no file is left.</exception>
    /// <exception cref="IOException">The backup directory cannot be written.</exception>
    public static Task<BackupResult> CreateAsync(HubDbOptions source, string backupDir,
        IReadOnlyDictionary<string, string> loggedTables,
        TimeProvider time, CancellationToken ct)
    {
        return CreateAsync(source, backupDir, loggedTables, [], null, time, null, ct);
    }

    /// <summary>
    ///     <see cref="CreateAsync(HubDbOptions, string, IReadOnlyDictionary{string, string}, TimeProvider, CancellationToken)" />,
    ///     and the copy must hold every table of <paramref name="requiredTables" /> (<see cref="TablesOf" />): the row counts
    ///     compare the copy with the source alone, so a table both have lost would pass them.
    /// </summary>
    public static Task<BackupResult> CreateAsync(HubDbOptions source, string backupDir,
        IReadOnlyDictionary<string, string> loggedTables,
        IReadOnlyCollection<string> requiredTables, TimeProvider time, CancellationToken ct)
    {
        return CreateAsync(source, backupDir, loggedTables, requiredTables, null, time, null, ct);
    }

    /// <summary>
    ///     <see
    ///         cref="CreateAsync(HubDbOptions, string, IReadOnlyDictionary{string, string}, IReadOnlyCollection{string}, TimeProvider, CancellationToken)" />
    ///     , the change log checked with the columns this build maps (<see cref="LogVerifier.MappedColumns" />): a column a
    ///     newer build added, which this build's log rows lack, must hold what this build's writes leave there (a binaries
    ///     rollback).
    /// </summary>
    public static Task<BackupResult> CreateAsync(HubDbOptions source, string backupDir,
        IReadOnlyDictionary<string, string> loggedTables,
        IReadOnlyCollection<string> requiredTables, IReadOnlyDictionary<string, IReadOnlySet<string>>? mappedColumns,
        TimeProvider time,
        CancellationToken ct)
    {
        return CreateAsync(source, backupDir, loggedTables, requiredTables, mappedColumns, time, null, ct);
    }

    /// <param name="afterCopy">Test seam: called with the closed temp file while the source snapshot is still open.</param>
    internal static Task<BackupResult> CreateAsync(HubDbOptions source, string backupDir,
        IReadOnlyDictionary<string, string> loggedTables,
        TimeProvider time, Action<string>? afterCopy, CancellationToken ct)
    {
        return CreateAsync(source, backupDir, loggedTables, [], null, time, afterCopy, ct);
    }

    /// <summary>The table names of a context's EF model (a view or a query type has none).</summary>
    public static IReadOnlyList<string> TablesOf(DbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        return
        [
            .. db.Model.GetEntityTypes().Select(t => t.GetTableName()).OfType<string>().Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
        ];
    }

    /// <summary>The tables of the storage layer's own model (the change log, the idempotency keys).</summary>
    public static IReadOnlyList<string> StorageTables()
    {
        // The model only: the connection is never opened.
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var db = new StorageDbContext(StorageDbContext.OptionsFor(connection));
        return TablesOf(db);
    }

    private static async Task<BackupResult> CreateAsync(HubDbOptions source, string backupDir,
        IReadOnlyDictionary<string, string> loggedTables,
        IReadOnlyCollection<string> requiredTables, IReadOnlyDictionary<string, IReadOnlySet<string>>? mappedColumns,
        TimeProvider time,
        Action<string>? afterCopy, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupDir);
        var started = time.GetTimestamp();
        Directory.CreateDirectory(backupDir);
        // Left by a run that was killed.
        foreach (var stale in Directory.EnumerateFiles(backupDir, "hub-*" + TempSuffix))
            File.Delete(stale);
        var final = Path.Combine(backupDir, FileName(time.GetUtcNow()));
        var temp = final + TempSuffix;
        List<string> problems;
        try
        {
            var counts = await Task.Run(() => Copy(source, temp, afterCopy), ct).ConfigureAwait(false);
            problems = await VerifyAsync(temp, counts, loggedTables, requiredTables, mappedColumns, ct)
                .ConfigureAwait(false);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }

        var path = problems.Count == 0 ? final : final + BadSuffix;
        File.Move(temp, path, true);
        Prune(backupDir);
        return new BackupResult(path, new FileInfo(path).Length, time.GetElapsedTime(started), problems.Count == 0,
            problems);
    }

    /// <summary>The file name of a verified copy made at <paramref name="at" /> (UTC, to the second).</summary>
    public static string FileName(DateTimeOffset at)
    {
        return string.Concat("hub-", at.UtcDateTime.ToString(Stamp, CultureInfo.InvariantCulture), "Z.db");
    }

    /// <summary>The copies in <paramref name="backupDir" />, newest first; other files are ignored.</summary>
    public static IReadOnlyList<BackupCopy> List(string backupDir)
    {
        if (!Directory.Exists(backupDir))
            return [];
        var copies = new List<BackupCopy>();
        foreach (var file in Directory.EnumerateFiles(backupDir, "hub-*"))
        {
            var m = CopyName().Match(Path.GetFileName(file));
            if (m.Success && DateTimeOffset.TryParseExact(m.Groups[1].Value, Stamp, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var at))
                copies.Add(new BackupCopy(file, at, !m.Groups[2].Success));
        }

        return [.. copies.OrderByDescending(c => c.At).ThenBy(c => c.Verified)];
    }

    /// <summary>
    ///     The snapshot's row counts, with the copy written to <paramref name="temp" /> as one rollback-journal file (no
    ///     <c>-wal</c> or <c>-shm</c>; the hub switches a restored file back to WAL).
    /// </summary>
    private static Dictionary<string, long> Copy(HubDbOptions source, string temp, Action<string>? afterCopy)
    {
        using var src = HubDb.Open(source, true);
        using var snapshot = src.BeginTransaction(true);
        // The first read pins the snapshot; the backup reads through the same transaction.
        var counts = Counts(src);
        using (var dst = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temp, Pooling = false }
                   .ToString()))
        {
            dst.Open();
            src.BackupDatabase(dst);
            using var cmd = dst.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=DELETE";
            cmd.ExecuteScalar();
        }

        afterCopy?.Invoke(temp);
        return counts;
    }

    [SuppressMessage("Performance", "CA1849",
        Justification = "Microsoft.Data.Sqlite runs its async transaction methods synchronously")]
    private static async Task<List<string>> VerifyAsync(string copy, Dictionary<string, long> sourceCounts,
        IReadOnlyDictionary<string, string> loggedTables,
        IReadOnlyCollection<string> requiredTables, IReadOnlyDictionary<string, IReadOnlySet<string>>? mappedColumns,
        CancellationToken ct)
    {
        var problems = new List<string>();
        var options = new HubDbOptions { Path = copy };
        try
        {
            using var c = HubDb.Open(options, true);
            using var tx = c.BeginTransaction(true);
            problems.AddRange(await IntegrityAsync(c, ct).ConfigureAwait(false));
            if (problems.Count > 0)
                return problems;

            var copied = Counts(c);
            foreach (var table in sourceCounts.Keys.Union(copied.Keys).Order(StringComparer.Ordinal))
            {
                var inSource = sourceCounts.TryGetValue(table, out var s)
                    ? s.ToString(CultureInfo.InvariantCulture)
                    : "no table";
                var inCopy = copied.TryGetValue(table, out var d)
                    ? d.ToString(CultureInfo.InvariantCulture)
                    : "no table";
                if (inSource != inCopy)
                    problems.Add($"{table}: {inSource} rows in the source, {inCopy} in the copy");
            }

            // A required table lost in the source too: the counts above agree.
            problems.AddRange(requiredTables.Where(t => !copied.ContainsKey(t)).Order(StringComparer.Ordinal)
                .Select(t => $"{t}: no such table in the copy"));

            problems.AddRange(await LogProblemsAsync(c, loggedTables, mappedColumns, ct).ConfigureAwait(false));
        }
        catch (SqliteException ex)
        {
            problems.Add($"copy unreadable: SQLite error {ex.SqliteErrorCode}");
        }
        catch (ArgumentException ex)
        {
            // A logged table the copy does not have.
            problems.Add("log: " + ex.Message);
        }
        finally
        {
            // The temp copy is renamed or deleted next.
            HubDb.Release(options);
        }

        return problems;
    }

    /// <summary>
    ///     The checks of a copy that need no source, for a copy this process changed itself (<c>preflight</c>):
    ///     <c>PRAGMA integrity_check</c>, every table of <paramref name="requiredTables" />, then <see cref="LogVerifier" />
    ///     over <paramref name="loggedTables" />. Problems as <see cref="BackupResult.Problems" />.
    /// </summary>
    public static Task<IReadOnlyList<string>> VerifyCopyAsync(HubDbOptions copy,
        IReadOnlyDictionary<string, string> loggedTables,
        IReadOnlyCollection<string> requiredTables, CancellationToken ct)
    {
        return VerifyCopyAsync(copy, loggedTables, requiredTables, null, ct);
    }

    /// <summary>
    ///     <see
    ///         cref="VerifyCopyAsync(HubDbOptions, IReadOnlyDictionary{string, string}, IReadOnlyCollection{string}, CancellationToken)" />
    ///     ,
    ///     the change log checked with the columns this build maps (<see cref="LogVerifier.MappedColumns" />), as a backup is.
    /// </summary>
    [SuppressMessage("Performance", "CA1849",
        Justification = "Microsoft.Data.Sqlite runs its async transaction methods synchronously")]
    public static async Task<IReadOnlyList<string>> VerifyCopyAsync(HubDbOptions copy,
        IReadOnlyDictionary<string, string> loggedTables,
        IReadOnlyCollection<string> requiredTables, IReadOnlyDictionary<string, IReadOnlySet<string>>? mappedColumns,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(requiredTables);
        try
        {
            using var c = HubDb.Open(copy, true);
            using var tx = c.BeginTransaction(true);
            var problems = await IntegrityAsync(c, ct).ConfigureAwait(false);
            if (problems.Count > 0)
                return problems;
            var tables = Tables(c);
            problems.AddRange(requiredTables.Where(t => !tables.Contains(t)).Order(StringComparer.Ordinal)
                .Select(t => $"{t}: no such table in the copy"));
            problems.AddRange(await LogProblemsAsync(c, loggedTables, mappedColumns, ct).ConfigureAwait(false));
            return problems;
        }
        catch (SqliteException ex)
        {
            return [$"copy unreadable: SQLite error {ex.SqliteErrorCode}"];
        }
        catch (ArgumentException ex)
        {
            // A logged table the copy does not have.
            return ["log: " + ex.Message];
        }
    }

    /// <summary>
    ///     <c>PRAGMA integrity_check</c>: one <c>integrity: ...</c> line per problem (at most 20); empty when it is
    ///     <c>ok</c>.
    /// </summary>
    private static async Task<List<string>> IntegrityAsync(SqliteConnection c, CancellationToken ct)
    {
        var problems = new List<string>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check";
        using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
            if (r.GetString(0) != "ok" && problems.Count < MaxProblems)
                problems.Add("integrity: " + r.GetString(0));
        return problems;
    }

    /// <summary>
    ///     One <c>log: &lt;entity&gt; #&lt;id&gt; ...</c> line per row the change log does not explain (at most 20, then a
    ///     count): only
    ///     the entity and the id leave the database.
    /// </summary>
    /// <exception cref="ArgumentException">A logged table the database does not have.</exception>
    private static async Task<List<string>> LogProblemsAsync(SqliteConnection c,
        IReadOnlyDictionary<string, string> loggedTables,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? mappedColumns, CancellationToken ct)
    {
        // A verifier line is "<entity> #<id>: <field> log=... row=...".
        var mismatched = (await LogVerifier.VerifyAsync(c, loggedTables, mappedColumns, ct).ConfigureAwait(false))
            .Select(l => l[..l.IndexOf(':', StringComparison.Ordinal)]).Distinct().ToList();
        List<string> problems =
            [.. mismatched.Take(MaxProblems).Select(row => $"log: {row} differs from its last log row")];
        if (mismatched.Count > MaxProblems)
            problems.Add($"log: {mismatched.Count - MaxProblems} more rows differ");
        return problems;
    }

    /// <summary>Rows per table (virtual tables and their shadow tables included), inside the connection's open transaction.</summary>
    private static Dictionary<string, long> Counts(SqliteConnection c)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var table in Tables(c))
        {
            using var cmd = c.CreateCommand();
            // An identifier cannot be a parameter; the name comes from this database's own catalog and is quoted.
            cmd.CommandText = string.Concat("SELECT count(*) FROM \"",
                table.Replace("\"", "\"\"", StringComparison.Ordinal), "\"");
            counts[table] = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        return counts;
    }

    /// <summary>The database's tables, virtual and shadow tables included, in name order.</summary>
    private static List<string> Tables(SqliteConnection c)
    {
        var tables = new List<string>();
        using var names = c.CreateCommand();
        names.CommandText =
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
        using var r = names.ExecuteReader();
        while (r.Read())
            tables.Add(r.GetString(0));
        return tables;
    }

    private static void Prune(string backupDir)
    {
        var copies = List(backupDir);
        foreach (var old in copies.Where(c => c.Verified).Skip(KeepVerified)
                     .Concat(copies.Where(c => !c.Verified).Skip(KeepBad)))
            File.Delete(old.Path);
    }

    [GeneratedRegex(@"^hub-(\d{8}-\d{6})Z\.db(\.bad)?\z")]
    private static partial Regex CopyName();
}