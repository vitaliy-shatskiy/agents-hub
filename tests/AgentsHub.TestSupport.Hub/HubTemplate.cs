using AgentsHub.Core;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.TestSupport;

/// <summary>
/// Puts an already migrated database where a test hub is about to start, so its start finds every migration applied. The
/// template is built by the hub's own <see cref="HubMigration.MigrateAsync" />, one per set of features and process.
/// </summary>
internal static class HubTemplate
{
    /// <summary>
    /// Nothing is placed over an existing file, nor in a folder that is not there: a start that makes its own data folder
    /// also makes its own database.
    /// </summary>
    public static async Task PlaceAsync(IServiceProvider services)
    {
        NoDiskFlush.Apply();
        var db = services.GetRequiredService<HubDbOptions>();
        var features = services.GetRequiredService<HubFeatures>();
        if (File.Exists(db.Path) || !Directory.Exists(Path.GetDirectoryName(db.Path)))
            return;
        await DbTemplates.CopyToAsync(db.Path, features,
            template => HubMigration.MigrateAsync(template, features, CancellationToken.None));
    }
}
