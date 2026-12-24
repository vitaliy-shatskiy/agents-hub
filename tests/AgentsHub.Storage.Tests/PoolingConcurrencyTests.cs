using System.Collections.Concurrent;
using System.Globalization;

namespace AgentsHub.Storage.Tests;

/// <summary>Stress run: Microsoft.Data.Sqlite before 10.0.13 could hand one pooled native connection to two readers under concurrent opens (dotnet/efcore#39012).</summary>
[Trait("Category", "Integration")]
public sealed class PoolingConcurrencyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("aghub-pool-race-").FullName;

    public void Dispose()
    {
        HubDbFiles.DeleteTree(_dir);
    }

    [Fact]
    public async Task ConcurrentReads_NeverShareAPooledConnection()
    {
        var db = new HubDbOptions { Path = Path.Combine(_dir, "race.db") };
        using (var c = HubDb.Open(db, false))
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE t (x); INSERT INTO t VALUES (1)";
            cmd.ExecuteNonQuery();
        }

        var reader = new HubReader(db);
        var ct = TestContext.Current.CancellationToken;
        var inUse = new ConcurrentDictionary<nint, byte>();
        var shared = 0;

        for (var round = 0; round < 200; round++)
        {
            // an empty pool each round: the window opens while the pool grows (a new connection per open)
            HubDb.Release(db);
            await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => reader.ReadAsync(async (c, token) =>
            {
                var handle = c.Handle!.DangerousGetHandle();
                if (!inUse.TryAdd(handle, 0))
                    Interlocked.Increment(ref shared);
                try
                {
                    await Task.Yield();
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = "SELECT x FROM t";
                    return Convert.ToInt64(await cmd.ExecuteScalarAsync(token), CultureInfo.InvariantCulture);
                }
                finally
                {
                    inUse.TryRemove(handle, out var _);
                }
            }, ct), ct)));
        }

        Assert.Equal(0, shared);
        HubDb.Release(db);
    }
}