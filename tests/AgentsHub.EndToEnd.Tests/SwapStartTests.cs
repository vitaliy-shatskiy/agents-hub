using AgentsHub.Contracts.Security;
using AgentsHub.Core;
using AgentsHub.Core.Embedding;
using AgentsHub.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     A swap-private start (<c>Hub:Swap</c>) migrates and serves only the installer's swap pipe: no agent write reaches it
///     before the installer commits.
/// </summary>
public sealed class SwapStartTests : IDisposable
{
    private const string Swap = "0123456789abcdef0123456789abcdef";

    /// <summary>Ordinal order.</summary>
    private static readonly string[] SwapHosted =
    [
        "AgentsHub.Core.BackupService", "AgentsHub.Core.FactUsageRecorder", "AgentsHub.Core.HubMigration",
        "AgentsHub.Core.HubWarmup", "AgentsHub.Core.Queue.QueueReplayService",
        "HotChocolate.AspNetCore.Warmup.RequestExecutorWarmupService",
        "Microsoft.AspNetCore.Hosting.GenericWebHostService"
    ];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));

    public SwapStartTests()
    {
        Directory.CreateDirectory(_root);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    [Fact]
    public async Task SwapStart_ServesOnlyTheSwapPipe()
    {
        await using var hub = TestHub.Create([$"--Hub:Swap={Swap}"]);
        await hub.StartCoreAsync();

        var pipes = Directory.GetFiles(@"\\.\pipe\").Select(Path.GetFileName).ToList();
        Assert.Contains(SwapPipe.Name(hub.PipeName, Swap), pipes);
        Assert.DoesNotContain(hub.PipeName, pipes);
        using var channel = TestHub.Channel(SwapPipe.Name(hub.PipeName, Swap));
        Assert.NotNull(await new Hub.HubClient(channel).ProjectsAsync(new ProjectsRequest { Envelope = TestHub.Owner },
            cancellationToken: Ct));
    }

    [Fact]
    public async Task SwapStart_AgentWriteQueued_NotReplayed_ThenReplayedByANormalStart()
    {
        await using var env = await CliTestEnv.CreateAsync();
        await env.StopHubAsync();
        await env.StartHubAsync(Swap);

        Assert.Equal(0, (await env.AghubAsync("add --title \"during the swap\"")).ExitCode);
        Assert.Single(Pending(env));
        // the installer's read; its success sends ReplayQueue, which a swap-private start answers without replaying
        var read = await env.AghubAsync("list --limit 1", pipe: SwapPipe.Name(env.PipeName, Swap));
        Assert.True(read.ExitCode == 0, read.Stderr);
        Assert.Single(Pending(env));

        await env.StopHubAsync();
        await env.StartHubAsync(); // replays at start
        Assert.Contains("during the swap", (await env.AghubAsync("list --status all")).Stdout);
        Assert.Empty(Pending(env));
    }

    [Fact]
    public async Task SwapStart_WritesNoChangeLogRowButTheMigrations()
    {
        await using (var hub = TestHub.Create([.. TestHub.AllFeatures, $"--Hub:Swap={Swap}"], Path.Combine(_root, "backup")))
        {
            await hub.StartCoreAsync();
            using var channel = TestHub.Channel(SwapPipe.Name(hub.PipeName, Swap));
            var client = new Hub.HubClient(channel);
            await client.ProjectsAsync(new ProjectsRequest { Envelope = TestHub.Owner }, cancellationToken: Ct);
            await client.ListAsync(new ListRequest { Envelope = TestHub.Owner, Limit = 1 }, cancellationToken: Ct);
            Assert.True((await client.BackupAsync(new BackupRequest { Envelope = TestHub.Owner, RunNow = true },
                cancellationToken: Ct)).LastVerified);
            // the swap start runs only these hosted services and none writes on its own; one added to a swap start fails here
            // until it is judged
            Assert.Equal(SwapHosted,
                hub.Services.GetServices<IHostedService>().Select(h => h.GetType().FullName!)
                    .Order(StringComparer.Ordinal));
            await hub.Services.GetRequiredService<FactUsageRecorder>().WhenIdleAsync(Ct);

            Assert.All(await hub.LogAsync(), r => Assert.Equal(LogSchemaSync.Op, r.Op));
        }

        // positive control: the same config, a normal start, logs the scheduler's seeded jobs
        await using var normal = TestHub.Create(TestHub.AllFeatures, Path.Combine(_root, "backup-normal"));
        await normal.StartCoreAsync();
        Assert.Contains(await normal.LogAsync(), r => r.Entity == "job" && r.Op != LogSchemaSync.Op);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SwapStart_RegistersNoWriterOfItsOwn(bool scheduling)
    {
        Type[] writers = [typeof(SchedulerService), typeof(FreshnessWatchers), typeof(EmbeddingPump)];
        Type[] normal = scheduling
            ? [typeof(SchedulerService), typeof(FreshnessWatchers)]
            : [typeof(FreshnessWatchers), typeof(EmbeddingPump)];

        Assert.Equal(normal.OrderBy(t => t.Name, StringComparer.Ordinal),
            Hosted(scheduling, null).Where(writers.Contains).OrderBy(t => t.Name, StringComparer.Ordinal));
        Assert.DoesNotContain(Hosted(scheduling, Swap), writers.Contains);
    }

    /// <summary>The hosted services of a memory hub with a memory root and embedding on.</summary>
    private IReadOnlyList<Type> Hosted(bool scheduling, string? swap)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Hub:DataPath"] = Path.Combine(_root, "hub.db"),
            ["Hub:Swap"] = swap,
            ["Memory:Enabled"] = "true",
            ["Graph:Enabled"] = "true",
            ["Search:Enabled"] = "true",
            ["Scheduling:Enabled"] = scheduling ? "true" : "false",
            ["Embedding:Enabled"] = "true",
            ["Embedding:RefreshMinutes"] = "1",
            ["Memory:Roots:0:Path"] = Directory.CreateDirectory(Path.Combine(_root, "memory")).FullName,
            ["Memory:Roots:0:Org"] = "Personal",
            ["Memory:Roots:0:ProjectKey"] = "DM"
        }).Build();
        var services = new ServiceCollection();
        Program.AddHubServices(services, config);
        // a factory registration (AddHostedService(s => ...)) keeps its type only in the delegate's: Func<IServiceProvider, T>
        return
        [
            .. services.Where(d => d.ServiceType == typeof(IHostedService))
                .Select(d => d.ImplementationType ?? d.ImplementationInstance?.GetType() ??
                    d.ImplementationFactory!.GetType().GenericTypeArguments[1])
        ];
    }

    [Theory]
    [InlineData("not-an-id")]
    [InlineData("0123456789abcdef0123456789abcdeg")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF")]
    public async Task SwapStart_MalformedId_Refused(string id)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var hub = await TestHub.StartAsync(args: [$"--Hub:Swap={id}"]);
        });
    }

    private static string[] Pending(CliTestEnv env)
    {
        return [.. Directory.GetFiles(env.QueueDir).Where(f => QueuedWrite.IsQueueFile(Path.GetFileName(f)))];
    }
}
