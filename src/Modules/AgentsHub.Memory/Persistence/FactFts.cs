using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace AgentsHub.Memory.Persistence;

/// <summary>FTS5 external-content index over <c>mem_Fact</c>, kept in sync by triggers.</summary>
/// <remarks>
/// Outside the EF model, and an EF table rebuild drops triggers silently, so they are recreated after every migration and the
/// index is checked at every start.
/// </remarks>
public static class FactFts
{
    public const string Table = "mem_FactFts";
    private const string Content = "mem_Fact";

    private const string Create = """
                                  CREATE VIRTUAL TABLE IF NOT EXISTS mem_FactFts USING fts5(Text, Why, HowToApply,
                                      content='mem_Fact', content_rowid='Id', tokenize='unicode61 remove_diacritics 2')
                                  """;

    private static readonly (string Name, string Create)[] Triggers =
    [
        ("mem_fact_fts_ai", """
                            CREATE TRIGGER mem_fact_fts_ai AFTER INSERT ON mem_Fact BEGIN
                                INSERT INTO mem_FactFts(rowid, Text, Why, HowToApply) VALUES (new.Id, new.Text, new.Why, new.HowToApply);
                            END
                            """),
        ("mem_fact_fts_ad", """
                            CREATE TRIGGER mem_fact_fts_ad AFTER DELETE ON mem_Fact BEGIN
                                INSERT INTO mem_FactFts(mem_FactFts, rowid, Text, Why, HowToApply) VALUES ('delete', old.Id, old.Text, old.Why, old.HowToApply);
                            END
                            """),
        ("mem_fact_fts_au", """
                            CREATE TRIGGER mem_fact_fts_au AFTER UPDATE OF Text, Why, HowToApply ON mem_Fact BEGIN
                                INSERT INTO mem_FactFts(mem_FactFts, rowid, Text, Why, HowToApply) VALUES ('delete', old.Id, old.Text, old.Why, old.HowToApply);
                                INSERT INTO mem_FactFts(rowid, Text, Why, HowToApply) VALUES (new.Id, new.Text, new.Why, new.HowToApply);
                            END
                            """)
    ];

    /// <summary>Creates the table and triggers, then checks the index and rebuilds it when it disagrees.</summary>
    /// <exception cref="InvalidOperationException">The index still fails its check after the rebuild.</exception>
    // CA1849: BeginTransaction
    [SuppressMessage("Performance", "CA1849",
        Justification = "Microsoft.Data.Sqlite runs its async transaction methods synchronously")]
    public static async Task EnsureAsync(SqliteConnection c, CancellationToken ct)
    {
        using (var tx = c.BeginTransaction(false))
        {
            await ExecAsync(c, Create, ct).ConfigureAwait(false);
            foreach (var (name, create) in Triggers)
            {
                await ExecAsync(c, "DROP TRIGGER IF EXISTS " + name, ct).ConfigureAwait(false);
                await ExecAsync(c, create, ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
        }

        if (await IsConsistentAsync(c, ct).ConfigureAwait(false))
            return;
        await ExecAsync(c, "INSERT INTO mem_FactFts(mem_FactFts) VALUES('rebuild')", ct).ConfigureAwait(false);
        if (!await IsConsistentAsync(c, ct).ConfigureAwait(false))
            throw new InvalidOperationException($"{Table} does not match {Content} after a rebuild");
    }

    public static async Task<IReadOnlyList<string>> MissingAsync(SqliteConnection c, CancellationToken ct)
    {
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var triggers = new HashSet<(string Name, string Table)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT type, name, tbl_name FROM sqlite_master WHERE type IN ('table', 'trigger')";
            using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
                if (r.GetString(0) == "table")
                    tables.Add(r.GetString(1));
                else
                    triggers.Add((r.GetString(1), r.GetString(2)));
        }

        return
        [
            .. Triggers.Where(t => !triggers.Contains((t.Name, Content))).Select(t => t.Name)
                .Prepend(tables.Contains(Table) ? null : Table).OfType<string>()
        ];
    }

    private static async Task<bool> IsConsistentAsync(SqliteConnection c, CancellationToken ct)
    {
        try
        {
            await ExecAsync(c, "INSERT INTO mem_FactFts(mem_FactFts, rank) VALUES('integrity-check', 1)", ct)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == raw.SQLITE_CORRUPT)
        {
            // FTS5 reports an index that disagrees with its content table as SQLITE_CORRUPT_VTAB
            return false;
        }

        using var cmd = c.CreateCommand();
        // a plain count(*) on an external-content table reads the content table; the indexed count is in _docsize
        cmd.CommandText = "SELECT (SELECT count(*) FROM mem_FactFts_docsize) = (SELECT count(*) FROM mem_Fact)";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) ==
               1;
    }

    private static async Task ExecAsync(SqliteConnection c, string sql, CancellationToken ct)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}

public static class MemoryDb
{
    public static Task EnsureDerivedAsync(SqliteConnection c, CancellationToken ct)
    {
        return FactFts.EnsureAsync(c, ct);
    }

    public static Task<IReadOnlyList<string>> MissingDerivedAsync(SqliteConnection c, CancellationToken ct)
    {
        return FactFts.MissingAsync(c, ct);
    }
}