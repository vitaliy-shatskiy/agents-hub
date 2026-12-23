using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt.Persistence;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Core;

/// <summary>
///     Migrates storage and the modules this hub runs (<see cref="HubModules.Contexts" />), then recreates the derived
///     objects (FTS tables and triggers). Runs in the starting phase, so it completes before the pipe opens.
/// </summary>
internal sealed class HubMigration(HubDbOptions db, HubFeatures features) : IHostedLifecycleService
{
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        CreateDataDirectory(db);
        return MigrateAsync(db, features, cancellationToken);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StoppingAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StoppedAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <summary>
    ///     The directory of the database file. The migration needs it, and so does the writer, which may open the file first.
    /// </summary>
    /// <exception cref="InvalidOperationException">The path names no file.</exception>
    internal static void CreateDataDirectory(HubDbOptions db)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(db.Path) ??
                                  throw new InvalidOperationException($"Hub:DataPath names no file: '{db.Path}'"));
    }

    /// <summary>
    ///     What the start does to the database, also run by <see cref="Preflight" /> on a copy: the derived objects live
    ///     inside the file.
    /// </summary>
    internal static Task MigrateAsync(HubDbOptions db, HubFeatures features, CancellationToken ct)
    {
        return HubDb.MigrateAsync(db, HubModules.Contexts(features).Select(m => m.Open),
            (c, t) => EnsureDerivedAsync(features, c, t),
            (c, t) => MissingDerivedAsync(features, c, t), ct);
    }

    private static async Task EnsureDerivedAsync(HubFeatures features, SqliteConnection c, CancellationToken ct)
    {
        await FtsSchema.EnsureAsync(c, ct).ConfigureAwait(false);
        if (features.Memory)
            await MemoryDb.EnsureDerivedAsync(c, ct).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<string>> MissingDerivedAsync(HubFeatures features, SqliteConnection c,
        CancellationToken ct)
    {
        return features.Memory
            ?
            [
                .. await FtsSchema.MissingAsync(c, ct).ConfigureAwait(false),
                .. await MemoryDb.MissingDerivedAsync(c, ct).ConfigureAwait(false)
            ]
            : await FtsSchema.MissingAsync(c, ct).ConfigureAwait(false);
    }
}
