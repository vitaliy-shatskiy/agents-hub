using System.IO.Pipes;
using System.Net;
using AgentsHub.Contracts;
using AgentsHub.Core;
using AgentsHub.Storage;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;

namespace AgentsHub.TestSupport;

/// <summary>The hub core in this process on its own pipe over a fresh temp database, with a client. Dispose stops the core and deletes the database.</summary>
public sealed class TestHub : IAsyncDisposable
{
    public const string RepoPath = @"C:\work\sandbox";

    private readonly WebApplication _app;
    private readonly GrpcChannel _channel;
    private readonly List<string> _copies = [];
    private bool _started;

    private TestHub(string? backupDir, string? dataPath, IReadOnlyList<string>? args)
    {
        PipeName = $"agents-hub-test-{Guid.NewGuid():N}";
        var dir = Path.Combine(Path.GetTempPath(), "aghub-tests");
        Directory.CreateDirectory(dir);
        Db = new HubDbOptions { Path = dataPath ?? Path.Combine(dir, $"{Guid.NewGuid():N}.db") };
        // the hub warns once at start that it has no backup directory: not a test's concern
        _app = Program.Build([
            $"--Hub:PipeName={PipeName}", $"--Hub:DataPath={Db.Path}", $"--Hub:BackupDir={backupDir}",
            "--Logging:LogLevel:Default=Warning", $"--Logging:LogLevel:{typeof(BackupService).FullName}=Error",
            .. args ?? []
        ], LazyGraphql.Apply);
        _channel = Channel(PipeName);
        Client = new Hub.HubClient(_channel);
    }

    public string PipeName { get; }
    public HubDbOptions Db { get; }
    public Hub.HubClient Client { get; }

    public IServiceProvider Services => _app.Services;

    public static Envelope Owner => new() { Agent = "owner", Cwd = RepoPath };

    /// <summary>The machine config that turns on every switch that is off by default.</summary>
    public static IReadOnlyList<string> AllFeatures { get; } =
        ["--Memory:Enabled=true", "--Graph:Enabled=true", "--Search:Enabled=true", "--Scheduling:Enabled=true"];

    public async ValueTask DisposeAsync()
    {
        _channel.Dispose();
        if (_started)
            await _app.StopAsync();
        await _app.DisposeAsync();
        foreach (var file in _copies.Prepend(Db.Path))
        {
            HubDb.Release(new HubDbOptions { Path = file });
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                File.Delete(file + suffix);
        }
    }

    /// <summary>A started hub.</summary>
    /// <param name="backupDir">The hub's backup directory; none: backups off.</param>
    /// <param name="dataPath">An existing database file to start on (deleted on dispose); none: a fresh temp database.</param>
    /// <param name="args">More machine config, as command-line arguments (<see cref="AllFeatures" />); none: the defaults.</param>
    public static async Task<TestHub> StartAsync(string? backupDir = null, string? dataPath = null,
        IReadOnlyList<string>? args = null)
    {
        var hub = new TestHub(backupDir, dataPath, args);
        await hub.StartCoreAsync();
        return hub;
    }

    /// <summary>A hub whose core is not started yet: its database file does not exist and its pipe is not open.</summary>
    /// <param name="backupDir">The hub's backup directory; none: backups off.</param>
    public static TestHub Create(IReadOnlyList<string>? args = null, string? backupDir = null)
    {
        return new TestHub(backupDir, null, args);
    }

    /// <summary>
    ///     A started hub (<see cref="StartAsync" />) with project <c>DM</c> seeded and <paramref name="count" /> tasks added
    ///     through
    ///     the <c>Add</c> rpc.
    /// </summary>
    public static async Task<TestHub> WithTasksAsync(int count, IReadOnlyList<string>? args = null,
        string? dataPath = null)
    {
        var hub = await StartAsync(dataPath: dataPath, args: args);
        try
        {
            await hub.SeedAsync();
            for (var i = 1; i <= count; i++)
                await hub.Client.AddAsync(new AddRequest { Envelope = Owner, Title = $"task {i}" });
            return hub;
        }
        catch
        {
            await hub.DisposeAsync();
            throw;
        }
    }

    public string CopyTo(string path)
    {
        _copies.Add(path);
        using var source = HubDb.Open(Db, true);
        using var copy =
            new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        copy.Open();
        source.BackupDatabase(copy);
        return path;
    }

    /// <summary>Test only: runs <paramref name="sql" /> on a connection of its own, past the writer and its change log.</summary>
    public void Sql(string sql)
    {
        using var c = HubDb.Open(Db, false);
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public async Task StartCoreAsync()
    {
        await HubTemplate.PlaceAsync(_app.Services);
        await _app.StartAsync();
        _started = true;
    }

    public async Task SeedAsync()
    {
        await Client.ProjectAddAsync(new ProjectAddRequest
        { Envelope = Owner, Key = "DM", Name = "Demo Project", RepoPath = RepoPath });
    }

    /// <summary>A client channel over the named pipe; the connect waits until the pipe exists.</summary>
    public static GrpcChannel Channel(string pipeName)
    {
        return GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions
        {
            HttpHandler = new SocketsHttpHandler
            {
                ConnectCallback = async (_, ct) =>
                {
                    var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                    try
                    {
                        await pipe.ConnectAsync(ct);
                        return pipe;
                    }
                    catch
                    {
                        await pipe.DisposeAsync();
                        throw;
                    }
                }
            }
        });
    }

    public IReadOnlyList<IPEndPoint> ListeningEndpoints()
    {
        return LiveHubFixture.TcpEndpoints(_app);
    }

    public async Task<IReadOnlyList<ChangeRow>> LogAsync()
    {
        await using var conn = HubDb.Open(Db, true);
        return await ChangeLogReader.SinceAsync(conn, null, 0, int.MaxValue, CancellationToken.None);
    }
}