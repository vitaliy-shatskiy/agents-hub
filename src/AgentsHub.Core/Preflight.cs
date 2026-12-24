using AgentsHub.Storage;

namespace AgentsHub.Core;

/// <summary>
///     <c>preflight --data &lt;copy&gt; [--enable A,B]</c>: migrates a COPY of the live database and verifies it as a
///     backup copy, so a breaking migration is found before the live file is touched. Exit 0 verified, 1 a problem, 2
///     could not run. Switches come from <c>--enable</c> only, never the machine config.
/// </summary>
public static class Preflight
{
    /// <summary>The line the verb prints on exit 0; the installer matches it.</summary>
    public const string Verified = "preflight: migrated copy verified";

    /// <returns>
    ///     The exit code and the problem lines (none on exit 0); problems name tables, entities and ids, never row
    ///     content.
    /// </returns>
    public static async Task<(int Exit, IReadOnlyList<string> Errors)> RunAsync(string[] args, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        var data = Arg(args, "--data");
        if (data is null || !File.Exists(data))
            return (2, [$"preflight: no database copy at {data ?? "(none given)"}"]);
        HubFeatures features;
        try
        {
            features = HubFeatures.FromSwitches(
                Arg(args, "--enable")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? []);
        }
        catch (InvalidOperationException ex)
        {
            return (2, [$"preflight: --enable: {ex.Message}"]);
        }

        var db = new HubDbOptions { Path = Path.GetFullPath(data) };
        try
        {
            return await MigrateAndVerifyAsync(db, features, ct).ConfigureAwait(false);
        }
        finally
        {
            // the installer deletes the copy next
            HubDb.Release(db);
        }
    }

    private static async Task<(int Exit, IReadOnlyList<string> Errors)> MigrateAndVerifyAsync(HubDbOptions db,
        HubFeatures features, CancellationToken ct)
    {
        try
        {
            await HubMigration.MigrateAsync(db, features, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (1, [$"preflight: the migration failed: {ex.GetBaseException().Message}"]);
        }

        var tables = HubModules.BackupTables(features);
        var problems = await HubBackup.VerifyCopyAsync(db, tables.Logged, tables.Required, tables.Mapped, ct)
            .ConfigureAwait(false);
        return problems.Count == 0 ? (0, []) : (1, problems);
    }

    private static string? Arg(string[] a, string name)
    {
        return Array.IndexOf(a, name) is var i and >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }
}