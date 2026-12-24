using AgentsHub.Memory.Persistence;
using AgentsHub.Sessions.Persistence;
using AgentsHub.Ubt.Persistence;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Sessions.Tests;

/// <summary>A temp hub with UBT, Sessions and Memory migrated. The members are static so every class copies one template; a lambda per class would key a template per class.</summary>
public static class MemoryCapsuleHub
{
    public static Task<TempHubDb> CreateAsync()
    {
        return TempHubDb.CreateAsync(
        [
            HubContextSpec.For<UbtDbContext>(o => new UbtDbContext(o), true),
            HubContextSpec.For<SessionsDbContext>(o => new SessionsDbContext(o), true),
            HubContextSpec.For<MemoryDbContext>(o => new MemoryDbContext(o), true)
        ], null, new DerivedSpec(EnsureAsync, MissingAsync));
    }

    private static async Task EnsureAsync(SqliteConnection c, CancellationToken ct)
    {
        await FtsSchema.EnsureAsync(c, ct);
        await MemoryDb.EnsureDerivedAsync(c, ct);
    }

    private static async Task<IReadOnlyList<string>> MissingAsync(SqliteConnection c, CancellationToken ct)
    {
        return [.. await FtsSchema.MissingAsync(c, ct), .. await MemoryDb.MissingDerivedAsync(c, ct)];
    }
}