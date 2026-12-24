using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace AgentsHub.Ubt.Persistence;

/// <summary>FTS5 external-content indexes over task and note text, kept in sync by triggers.</summary>
/// <remarks>
/// They are outside the EF model, and an EF table rebuild drops triggers silently, so they are recreated after every migration
/// and checked at every start.
/// </remarks>
public static class FtsSchema
{
    private static readonly Index[] Indexes =
    [
        new("ubt_TaskFts", "ubt_Task",
            """
            CREATE VIRTUAL TABLE IF NOT EXISTS ubt_TaskFts USING fts5(Title, Description, Design, Acceptance,
                content='ubt_Task', content_rowid='Id', tokenize='unicode61 remove_diacritics 2')
            """,
            [
                ("ubt_task_fts_ai", """
                                    CREATE TRIGGER ubt_task_fts_ai AFTER INSERT ON ubt_Task BEGIN
                                        INSERT INTO ubt_TaskFts(rowid, Title, Description, Design, Acceptance)
                                            VALUES (new.Id, new.Title, new.Description, new.Design, new.Acceptance);
                                    END
                                    """),
                ("ubt_task_fts_ad", """
                                    CREATE TRIGGER ubt_task_fts_ad AFTER DELETE ON ubt_Task BEGIN
                                        INSERT INTO ubt_TaskFts(ubt_TaskFts, rowid, Title, Description, Design, Acceptance)
                                            VALUES ('delete', old.Id, old.Title, old.Description, old.Design, old.Acceptance);
                                    END
                                    """),
                ("ubt_task_fts_au", """
                                    CREATE TRIGGER ubt_task_fts_au AFTER UPDATE ON ubt_Task BEGIN
                                        INSERT INTO ubt_TaskFts(ubt_TaskFts, rowid, Title, Description, Design, Acceptance)
                                            VALUES ('delete', old.Id, old.Title, old.Description, old.Design, old.Acceptance);
                                        INSERT INTO ubt_TaskFts(rowid, Title, Description, Design, Acceptance)
                                            VALUES (new.Id, new.Title, new.Description, new.Design, new.Acceptance);
                                    END
                                    """)
            ],
            "INSERT INTO ubt_TaskFts(ubt_TaskFts, rank) VALUES('integrity-check', 1)",
            "SELECT (SELECT count(*) FROM ubt_TaskFts_docsize) = (SELECT count(*) FROM ubt_Task)",
            "INSERT INTO ubt_TaskFts(ubt_TaskFts) VALUES('rebuild')"),
        new("ubt_TaskNoteFts", "ubt_TaskNote",
            """
            CREATE VIRTUAL TABLE IF NOT EXISTS ubt_TaskNoteFts USING fts5(Text,
                content='ubt_TaskNote', content_rowid='Id', tokenize='unicode61 remove_diacritics 2')
            """,
            [
                ("ubt_tasknote_fts_ai", """
                                        CREATE TRIGGER ubt_tasknote_fts_ai AFTER INSERT ON ubt_TaskNote BEGIN
                                            INSERT INTO ubt_TaskNoteFts(rowid, Text) VALUES (new.Id, new.Text);
                                        END
                                        """),
                ("ubt_tasknote_fts_ad", """
                                        CREATE TRIGGER ubt_tasknote_fts_ad AFTER DELETE ON ubt_TaskNote BEGIN
                                            INSERT INTO ubt_TaskNoteFts(ubt_TaskNoteFts, rowid, Text) VALUES ('delete', old.Id, old.Text);
                                        END
                                        """),
                ("ubt_tasknote_fts_au", """
                                        CREATE TRIGGER ubt_tasknote_fts_au AFTER UPDATE ON ubt_TaskNote BEGIN
                                            INSERT INTO ubt_TaskNoteFts(ubt_TaskNoteFts, rowid, Text) VALUES ('delete', old.Id, old.Text);
                                            INSERT INTO ubt_TaskNoteFts(rowid, Text) VALUES (new.Id, new.Text);
                                        END
                                        """)
            ],
            "INSERT INTO ubt_TaskNoteFts(ubt_TaskNoteFts, rank) VALUES('integrity-check', 1)",
            "SELECT (SELECT count(*) FROM ubt_TaskNoteFts_docsize) = (SELECT count(*) FROM ubt_TaskNote)",
            "INSERT INTO ubt_TaskNoteFts(ubt_TaskNoteFts) VALUES('rebuild')")
    ];

    /// <summary>Creates the tables and triggers, then checks each index and rebuilds it when it disagrees with its content.</summary>
    /// <exception cref="InvalidOperationException">An index still fails its check after the rebuild.</exception>
    // CA1849: BeginTransaction
    [SuppressMessage("Performance", "CA1849",
        Justification = "Microsoft.Data.Sqlite runs its async transaction methods synchronously")]
    public static async Task EnsureAsync(SqliteConnection c, CancellationToken ct)
    {
        using (var tx = c.BeginTransaction(false))
        {
            foreach (var x in Indexes)
            {
                await ExecAsync(c, x.Create, ct).ConfigureAwait(false);
                foreach (var (name, create) in x.Triggers)
                {
                    await ExecAsync(c, "DROP TRIGGER IF EXISTS " + name, ct).ConfigureAwait(false);
                    await ExecAsync(c, create, ct).ConfigureAwait(false);
                }
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
        }

        foreach (var x in Indexes)
        {
            if (await IsConsistentAsync(c, x, ct).ConfigureAwait(false))
                continue;
            await ExecAsync(c, x.Rebuild, ct).ConfigureAwait(false);
            if (!await IsConsistentAsync(c, x, ct).ConfigureAwait(false))
                throw new InvalidOperationException($"{x.Table} does not match {x.Content} after a rebuild");
        }
    }

    /// <summary>The FTS tables and triggers that are absent; empty when all are in place.</summary>
    public static async Task<IReadOnlyList<string>> MissingAsync(SqliteConnection c, CancellationToken ct)
    {
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var triggers = new HashSet<(string Name, string Table)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT type, name, tbl_name FROM sqlite_master WHERE type IN ('table', 'trigger')";
            using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
                if (string.Equals(r.GetString(0), "table", StringComparison.Ordinal))
                    tables.Add(r.GetString(1));
                else
                    triggers.Add((r.GetString(1), r.GetString(2)));
        }

        return
        [
            .. Indexes.SelectMany(x => x.Triggers.Where(t => !triggers.Contains((t.Name, x.Content)))
                .Select(t => t.Name)
                .Prepend(tables.Contains(x.Table) ? null : x.Table).OfType<string>())
        ];
    }

    // CA2100: x.Count is a constant of the Indexes table above
    [SuppressMessage("Security", "CA2100", Justification = "the SQL is a constant of the Indexes table")]
    private static async Task<bool> IsConsistentAsync(SqliteConnection c, Index x, CancellationToken ct)
    {
        try
        {
            await ExecAsync(c, x.Check, ct).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == raw.SQLITE_CORRUPT)
        {
            // FTS5 reports an index that disagrees with its content table as SQLITE_CORRUPT_VTAB
            return false;
        }

        using var cmd = c.CreateCommand();
        cmd.CommandText = x.Count;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) ==
               1;
    }

    // CA2100: every caller passes a constant of the Indexes table above
    [SuppressMessage("Security", "CA2100", Justification = "every SQL text is a constant of the Indexes table")]
    private static async Task ExecAsync(SqliteConnection c, string sql, CancellationToken ct)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <param name="Count">
    /// True when the index holds one entry per content row; the count comes from <c>_docsize</c>, since <c>count(*)</c> reads the content table.
    /// </param>
    private sealed record Index(
        string Table,
        string Content,
        string Create,
        (string Name, string Create)[] Triggers,
        string Check,
        string Count,
        string Rebuild);
}