using AgentsHub.Install.Tests.Fakes.UpgradeFinish;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The upgrade's SQLite reads on real files: the set is copied whole through the port into <c>&lt;root&gt;\probe</c>, read
///     there with WAL recovery (rows only in the -wal count), and the probe removed; the set itself is never opened.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqliteUpgradeDatabaseTests : IDisposable
{
    private readonly SqliteSetWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
    }

    [Fact]
    public void ReadSnapshot_RowsOnlyInTheWal_CountedFromAProbeCopy()
    {
        _world.Arrange([(1, "insert"), (2, "update"), (3, "update")], [(4, "insert"), (5, "delete")], _world.Set);
        var probe = Path.Join(_world.Set, "probe");
        var from = _world.Fake.Log.Calls.Count;

        var read = new SqliteUpgradeDatabase(_world.Fake.Machine.Files).ReadSnapshot(_world.Set, SqliteSetWorld.Leaf);

        Assert.Equal(new SnapshotRead("ok", 5), read);
        var writes = _world.Fake.Log.Calls.Skip(from).Where(c => !c.StartsWith("file stat ", StringComparison.Ordinal)).ToList();
        Assert.Equal(
        [
            $"file create-directory {probe}",
            $@"file copy {_world.Set}\hub.db {probe}\hub.db",
            $@"file copy {_world.Set}\hub.db-wal {probe}\hub.db-wal",
            $@"file copy {_world.Set}\hub.db-shm {probe}\hub.db-shm",
            $"file delete-tree {probe}",
        ], writes);
    }

    [Fact]
    public void CountAccepted_AboveSince_SchemaRowsLeftOut()
    {
        _world.Arrange([(1, "insert"), (2, "schema")], [(3, "update"), (4, "schema"), (5, "delete")], _world.Root);

        var accepted = new SqliteUpgradeDatabase(_world.Fake.Machine.Files).CountAccepted(_world.Set, SqliteSetWorld.Leaf, _world.Root, 1);

        Assert.Equal(new AcceptedRows(2, 3, 5), accepted);
        Assert.Null(_world.Fake.Files.Stat(Path.Join(_world.Root, "probe")));
    }

    [Fact]
    public void CountAccepted_NothingAbove_ZeroRange()
    {
        _world.Arrange([(1, "insert")], [(2, "schema")], _world.Root);

        var accepted = new SqliteUpgradeDatabase(_world.Fake.Machine.Files).CountAccepted(_world.Set, SqliteSetWorld.Leaf, _world.Root, 1);

        Assert.Equal(new AcceptedRows(0, 0, 0), accepted);
    }

    [Fact]
    public void ReadSnapshot_ProbeLeftByAnEarlierRun_ReplacedThenRemoved()
    {
        _world.Arrange([(1, "insert")], [], _world.Set);
        var probe = Path.Join(_world.Set, "probe");
        _world.Fake.Files.AddFile(Path.Join(probe, "stale.db"), [1]);
        var from = _world.Fake.Log.Writes.Count;

        var read = new SqliteUpgradeDatabase(_world.Fake.Machine.Files).ReadSnapshot(_world.Set, SqliteSetWorld.Leaf);

        Assert.Equal(new SnapshotRead("ok", 1), read);
        var writes = _world.Fake.Log.Writes.Skip(from).ToList();
        Assert.Equal($"file delete-tree {probe}", writes[0]);
        Assert.Equal($"file create-directory {probe}", writes[1]);
        Assert.Null(_world.Fake.Files.Stat(probe));
    }
}
