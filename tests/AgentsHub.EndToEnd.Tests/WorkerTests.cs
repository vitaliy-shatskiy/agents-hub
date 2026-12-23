using System.Globalization;
using System.Text.RegularExpressions;
using AgentsHub.Core;
using AgentsHub.Core.Embedding;
using AgentsHub.Scheduling;
using AgentsHub.Search.Embeddings;
using AgentsHub.Worker.Indexer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using CoreProgram = AgentsHub.Core.Program;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The worker's host, the core's activator and the model over the pipe.</summary>
public sealed partial class WorkerTests : IDisposable
{
    private const string NeedsThePipe = "the worker listens on a Windows named pipe";

    /// <summary>The built worker executable of this test build's configuration.</summary>
    private static readonly string WorkerExe = Path.Combine(RepoRoot.Find(), "src", "Workers",
        "AgentsHub.Worker.Indexer", "bin",
        Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)))!,
        "net10.0", EmbeddingConfig.WorkerFile);

    private readonly ListLog<WorkerActivator> _log = new();
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-worker-").FullName;

    private readonly CountingClock _time =
        new(DateTimeOffset.Parse("2026-10-07T06:00:00Z", CultureInfo.InvariantCulture));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    /// <summary>Shaped as a model directory for the activator's look; its model file is not a model.</summary>
    private string ModelDir()
    {
        var dir = Path.Combine(_root, "model");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, EmbeddingModelDirectory.ModelFile), "not an onnx model");
        File.WriteAllText(Path.Combine(dir, EmbeddingModelDirectory.VocabFile),
            "[PAD]\n[UNK]\n[CLS]\n[SEP]\n[MASK]\nkettle\n");
        return dir;
    }

    private EmbeddingConfig Config(string model = "fake-model-1")
    {
        return EmbeddingConfig.None with
        {
            Enabled = true,
            ModelDir = ModelDir(),
            ModelName = model,
            PipePrefix = $"agents-hub-test-indexer-{Guid.NewGuid():N}",
            WorkerPath = WorkerExe,
            DataDir = _root,
            Ready = TimeSpan.FromSeconds(10)
        };
    }

    private WorkerActivator Activator(IWorkerLauncher launcher, EmbeddingConfig? config = null, IEcoSignal? eco = null)
    {
        return new WorkerActivator(launcher, config ?? Config(), eco ?? new Eco(), _time, _log);
    }

    /// <summary>An activator on the real clock (the in-process host needs real time to open its pipe).</summary>
    private WorkerActivator RealTimeActivator(IWorkerLauncher launcher, EmbeddingConfig config)
    {
        return new WorkerActivator(launcher, config, new Eco(), TimeProvider.System, _log);
    }

    private static async Task EventuallyAsync(Func<bool> condition, string what)
    {
        await Poll.UntilAsync(condition, what, TestTimeouts.Hang, Ct);
    }

    /// <summary>
    ///     Moves the fake clock while <paramref name="call" /> runs: the in-process worker opens its pipe on real time, so
    ///     the first look can miss it.
    /// </summary>
    private async Task PumpedAsync(Task call, string what)
    {
        await Poll.UntilAsync(() =>
        {
            if (call.IsCompleted)
                return true;
            _time.Advance(TimeSpan.FromMilliseconds(100));
            return false;
        }, what, TestTimeouts.Hang, Ct);
        await call; // the call's own failure surfaces here, as a plain await of it would
    }

    [Fact]
    public async Task DefaultConfig_RegistersNothingOfEmbedding()
    {
        // a model directory in the config changes nothing while the switch is off; the writer opens the database when the hosted
        // services are built, so its directory exists
        Directory.CreateDirectory(Path.Combine(_root, "data"));
        foreach (var extra in new[]
                 {
                     new Dictionary<string, string?>(StringComparer.Ordinal),
                     new(StringComparer.Ordinal) { ["Embedding:ModelDir"] = ModelDir(), ["Embedding:Enabled"] = "false" }
                 })
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            { ["Hub:DataPath"] = Path.Combine(_root, "data", "hub.db") })
                .AddInMemoryCollection(extra).Build();
            var services = new ServiceCollection();
            services.AddLogging();
            CoreProgram.AddHubServices(services, config);
            await using var s = services.BuildServiceProvider();

            Assert.Null(s.GetService<EmbeddingConfig>());
            Assert.Null(s.GetService<IEmbeddingModel>());
            Assert.Null(s.GetService<WorkerEmbeddingModel>());
            Assert.Null(s.GetService<WorkerActivator>());
            Assert.Null(s.GetService<IWorkerLauncher>());
            Assert.Null(s.GetService<IEcoSignal>());
            Assert.Null(s.GetService<IVectorIndex>());
            Assert.Null(s.GetService<EmbedJob>());
            Assert.Empty(s.GetServices<IJobRunner>());
            Assert.DoesNotContain(s.GetServices<IHostedService>(),
                h => string.Equals(h.GetType().Namespace, typeof(WorkerActivator).Namespace, StringComparison.Ordinal));
        }

        Assert.False(Directory.Exists(Path.Combine(_root, "data", "vectors")));
        Assert.Equal(EmbeddingConfig.None,
            EmbeddingConfig.From(new ConfigurationBuilder().Build(), HubFeatures.None, _root));
    }

    [Theory]
    [InlineData("Embedding:Enabled", "true", "Embedding:Enabled needs Search:Enabled")]
    [InlineData("Embedding:Enabled", "on", "Embedding:Enabled 'on' is not true or false")]
    public void EmbeddingEnabled_WithoutSearch_RefusesTheStart(string key, string value, string message)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { [key] = value })
            .Build();

        Assert.Contains(message,
            Assert.Throws<InvalidOperationException>(() => CoreProgram.AddHubServices(new ServiceCollection(), config))
                .Message);
    }

    [Theory]
    [InlineData("Threads", "0")]
    [InlineData("BatchSize", "many")]
    [InlineData("Pooling", "max")]
    [InlineData("IdleStopMinutes", "0")]
    [InlineData("QueryTimeoutSeconds", "0")]
    [InlineData("QueryTimeoutSeconds", "4")] // past the CLI's 5 s deadline less its margin
    [InlineData("RecycleAfterTimeouts", "-2")]
    public void EmbeddingConfig_AValueItWouldMisread_RefusesTheStart(string key, string value)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        { ["Embedding:Enabled"] = "true", [$"Embedding:{key}"] = value }).Build();

        Assert.Contains($"Embedding:{key}",
            Assert.Throws<InvalidOperationException>(() =>
                EmbeddingConfig.From(config, new HubFeatures(true, true, true, false), _root)).Message);
    }

    [Fact]
    public void EmbeddingConfig_Defaults_AndTheWorkersCommandLine()
    {
        var dir = ModelDir();
        var config = EmbeddingConfig.From(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Embedding:Enabled"] = "true", ["Embedding:ModelDir"] = dir + Path.DirectorySeparatorChar
            }).Build(), new HubFeatures(true, true, true, false), _root);

        Assert.Equal(("model", 0, 512, "mean", 2, 8, 400_000), (config.ModelName, config.Dimensions,
            config.MaxInputTokens, config.Pooling, config.Threads,
            config.BatchSize, config.MaxBatchChars));
        Assert.Equal(
            (EmbeddingConfig.DefaultPipe, Path.Combine(AppContext.BaseDirectory, EmbeddingConfig.WorkerFile), null),
            (config.PipePrefix, config.WorkerPath, config.PowerFlagPath));
        Assert.Equal(
            (TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(2), 3, TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(10),
                TimeSpan.FromMinutes(5)),
            (config.CallTimeout, config.QueryTimeout, config.RecycleAfterTimeouts, config.Ready, config.IdleStop,
                config.RefreshEvery));
        // the worker reads what the core was configured with, on the pipe of this start, and is told to watch its parent
        var worker = WorkerOptions.From(new ConfigurationBuilder()
            .AddCommandLine([.. config.WorkerArguments("agents-hub.indexer-42-abc")]).Build());
        Assert.Equal(
            new WorkerOptions("agents-hub.indexer-42-abc", dir + Path.DirectorySeparatorChar, "model", BatchSize: 8,
                WatchParent: true), worker);
    }

    [Fact]
    public async Task EmbeddingEnabled_NoModelDirectory_CoreStartsAndStops_ModelIsUnavailable()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        // the whole core on its pipe, the embedding on, no model anywhere: it starts, serves and stops
        await using (var hub = await TestHub.StartAsync(args:
                         [.. TestHub.AllFeatures, "--Embedding:Enabled=true", "--Embedding:RefreshMinutes=1"]))
        {
            await hub.SeedAsync();
            Assert.Equal("DM-1",
                (await hub.Client.AddAsync(new AddRequest { Envelope = TestHub.Owner, Title = "served" },
                    cancellationToken: Ct)).Task.DisplayId);
        }

        var launcher = new FakeLauncher();
        await using var activator = Activator(launcher, Config() with { ModelDir = null });
        using var model = new WorkerEmbeddingModel(activator, Config() with { ModelDir = null });
        var none = await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
            model.EmbedAsync(["a query"], EmbedRole.Passage, Ct));
        Assert.Contains("no model directory is configured", none.Message);
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task Worker_ListensOnPipeOnly()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        await using var worker = await TestWorker.StartAsync(new HashModel());

        Assert.Equal([$"http://pipe:/{worker.Pipe}"], worker.Addresses);
        Assert.True(WorkerPipes.Exists(worker.Pipe));
        Assert.False(WorkerPipes.Exists(worker.Pipe + "-absent"));
    }

    [Fact]
    public async Task Embed_OverPipe_SameAsInProcess_OnAPipeOfItsOwn()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var inProcess = new HashModel();
        await using var launcher = new InProcessLauncher(inProcess);
        var config = Config();
        await using var activator = RealTimeActivator(launcher, config);
        using var model = new WorkerEmbeddingModel(activator, config);
        string[] texts =
            ["The kettle is descaled monthly.", "Чайник очищують від накипу щомісяця.", "", "Builds run with nice."];
        Assert.Equal(0, model.Info.Dimensions); // not configured: the worker says it

        var vectors = await model.EmbedAsync(texts, EmbedRole.Passage, Ct);

        Assert.Equal(texts.Select(inProcess.Vector), vectors.Select(v => v.ToArray()));
        Assert.Equal(new EmbeddingModelInfo("fake-model-1", 32, 512), model.Info);
        Assert.Equal(1, activator.Starts);
        // the pipe of this start: the prefix, the core's process id, a random suffix
        Assert.Matches($"^{Regex.Escape(config.PipePrefix)}-{Environment.ProcessId}-[0-9a-f]{{12}}$",
            Assert.Single(launcher.Pipes));
        Assert.Empty(await model.EmbedAsync([], EmbedRole.Passage, Ct));
    }

    [Fact]
    public async Task Role_ReachesTheWorker_OverThePipe()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var inProcess = new HashModel();
        await using var launcher = new InProcessLauncher(inProcess);
        var config = Config();
        await using var activator = RealTimeActivator(launcher, config);
        using var model = new WorkerEmbeddingModel(activator, config);
        var query = new QueryEmbeddingModel(model, new Eco(), config, new ListLog<QueryEmbeddingModel>());

        await model.EmbedAsync(["a fact's text"], EmbedRole.Passage, Ct);
        await query.EmbedAsync(["kettle"], EmbedRole.Query, Ct);
        await model.EmbedAsync(["another fact"], EmbedRole.Passage, Ct);

        Assert.Equal([EmbedRole.Passage, EmbedRole.Query, EmbedRole.Passage], inProcess.Roles);
    }

    [Fact]
    public void EmbeddingConfig_Prefixes_ReachTheWorker_BothFormOneKey()
    {
        var config = EmbeddingConfig.From(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Embedding:Enabled"] = "true", ["Embedding:ModelDir"] = ModelDir(), ["Embedding:ModelName"] = "e5",
                ["Embedding:QueryPrefix"] = "query: ", ["Embedding:PassagePrefix"] = "passage: ",
                ["Embedding:Pooling"] = "CLS"
            }).Build(), new HubFeatures(true, true, true, false), _root);

        var worker = WorkerOptions.From(new ConfigurationBuilder()
            .AddCommandLine([.. config.WorkerArguments("agents-hub.indexer-42-abc")]).Build());

        Assert.Equal(("query: ", "passage: ", "cls"), (config.QueryPrefix, config.PassagePrefix, config.Pooling));
        Assert.Equal(("query: ", "passage: ", PoolingKind.Cls),
            (worker.QueryPrefix, worker.PassagePrefix, worker.Pooling)); // the spaces survive
        Assert.Equal(config.Recipe, worker.Recipe);
        Assert.Matches("^e5#[0-9a-f]{8}$", config.ModelKey);
        Assert.Equal(config.ModelKey, worker.Recipe.KeyFor(worker.ModelName!));
        // the default recipe keeps the plain name: a hub that sets no prefix keeps its vectors
        Assert.Equal("fake-model-1", Config().ModelKey);
        var bad = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        { ["Embedding:Enabled"] = "true", ["Embedding:QueryPrefix"] = "query:\t" }).Build();
        Assert.Contains("Embedding:QueryPrefix",
            Assert.Throws<InvalidOperationException>(() =>
                EmbeddingConfig.From(bad, new HubFeatures(true, true, true, false), _root)).Message);
    }

    [Fact]
    public async Task WorkerWithAnotherRecipe_IsAnotherModel_GetsNoText()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        // the worker was started without the prefixes this hub is configured with: its name is the plain one, the hub's key is not
        var plain = new HashModel();
        await using var launcher = new InProcessLauncher(plain);
        var config = Config() with { QueryPrefix = "query: ", PassagePrefix = "passage: " };
        await using var activator = RealTimeActivator(launcher, config);
        using var model = new WorkerEmbeddingModel(activator, config);

        var refused =
            await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
                model.EmbedAsync(["a fact's text"], EmbedRole.Passage, Ct));

        Assert.Contains($"serves model 'fake-model-1', this hub is configured for '{config.ModelKey}'",
            refused.Message);
        Assert.Empty(plain.Calls);
    }

    [Fact]
    public async Task PipeServedByAnotherProcess_GetsNoText_IsUnavailable()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        // the server on the started worker's pipe is not the started process (the id the launcher got differs)
        var squatter = new HashModel();
        await using var launcher = new InProcessLauncher(squatter) { ReportedId = Environment.ProcessId + 1 };
        var config = Config();
        await using var activator = RealTimeActivator(launcher, config);
        using var model = new WorkerEmbeddingModel(activator, config);

        var refused =
            await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
                model.EmbedAsync(["a fact's text"], EmbedRole.Passage, Ct));

        Assert.Contains($"not the embedding worker {Environment.ProcessId + 1}", refused.Message);
        Assert.Empty(squatter.Calls);
    }

    [Fact]
    public async Task APipeOfTheOldFixedName_IsIgnored()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var squatter = new HashModel();
        var ours = new HashModel();
        var config = Config();
        await using var old = await TestWorker.StartAsync(squatter, pipe: config.PipePrefix);
        await using var launcher = new InProcessLauncher(ours);
        await using var activator = RealTimeActivator(launcher, config);
        using var model = new WorkerEmbeddingModel(activator, config);

        await model.EmbedAsync(["a fact's text"], EmbedRole.Passage, Ct);

        Assert.Empty(squatter.Calls);
        Assert.Single(ours.Calls);
        Assert.NotEqual(config.PipePrefix, Assert.Single(launcher.Pipes), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Embed_OverPipe_SplitsByBatchSizeAndCharCeiling()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var inProcess = new HashModel();
        // the worker refuses a call over these ceilings: the core must stay within them by itself
        await using var launcher = new InProcessLauncher(inProcess, 2, 1000);
        var config = Config() with { BatchSize = 2, MaxBatchChars = 1000 };
        await using var activator = RealTimeActivator(launcher, config);
        using var model = new WorkerEmbeddingModel(activator, config);
        var longText = new string('k', 1500);
        string[] texts = ["a", "b", "c", new('x', 600), new('y', 500), longText, "z"];

        var vectors = await model.EmbedAsync(texts, EmbedRole.Passage, Ct);

        Assert.Equal(7, vectors.Count);
        Assert.Equal([2, 2, 1, 1, 1],
            inProcess.Calls.Select(c => c.Count)); // a b | c x600 | y500 | the long one, cut | z
        Assert.All(inProcess.Calls, c => Assert.True(c.Sum(t => t.Length) <= 1000));
        Assert.Equal(inProcess.Vector(longText[..1000]), vectors[5].ToArray());
        Assert.Equal(inProcess.Vector("z"), vectors[6].ToArray());
    }

    [Fact]
    public async Task BadVector_OverPipe_ArrivesEmpty_TheOthersIntact()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var nan = new float[32];
        nan[7] = float.NaN;
        var inProcess = new HashModel
        {
            Script = t =>
            {
                if (string.Equals(t, "poisoned", StringComparison.Ordinal))
                    return nan;
                return string.Equals(t, "short", StringComparison.Ordinal) ? new float[5] : null;
            }
        };
        await using var launcher = new InProcessLauncher(inProcess);
        var config = Config();
        await using var activator = RealTimeActivator(launcher, config);
        using var model = new WorkerEmbeddingModel(activator, config);

        var vectors = await model.EmbedAsync(["good", "poisoned", "short", "also good"], EmbedRole.Passage, Ct);

        Assert.Equal([32, 0, 0, 32], vectors.Select(v => v.Length));
        Assert.Equal(inProcess.Vector("also good"), vectors[3].ToArray());
    }

    [Fact]
    public async Task ProtocolMismatch_IsUnavailable_NoTextIsSent()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        if (!OperatingSystem.IsWindows())
            return;
        var old = new UnversionedEmbedder();
        await using var launcher = new InProcessLauncher(new HashModel())
        {
            Host = pipe =>
            {
                if (!OperatingSystem.IsWindows())
                    throw new PlatformNotSupportedException(NeedsThePipe);
                var builder = WebApplication.CreateBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.UseNamedPipes(o => o.CurrentUserOnly = true);
                builder.WebHost.ConfigureKestrel(k => k.ListenNamedPipe(pipe, l => l.Protocols = HttpProtocols.Http2));
                builder.Services.AddGrpc();
                builder.Services.AddSingleton(old);
                var app = builder.Build();
                app.MapGrpcService<UnversionedEmbedder>();
                app.Start();
                return app;
            }
        };
        var config = Config();
        await using var activator = RealTimeActivator(launcher, config);
        using var model = new WorkerEmbeddingModel(activator, config);

        var refused =
            await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
                model.EmbedAsync(["a fact's text"], EmbedRole.Passage, Ct));

        Assert.Contains($"speaks Embedder protocol 0, this hub {EmbedderProtocol.Version}", refused.Message);
        Assert.Equal(0, old.Embeds);
    }

    [Fact]
    public async Task WorkerServesAnotherModel_IsUnavailable_NoTextIsSent()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var inProcess = new HashModel("another-model");
        await using var launcher = new InProcessLauncher(inProcess);
        var config = Config();
        await using var activator = RealTimeActivator(launcher, config);
        using var model = new WorkerEmbeddingModel(activator, config);
        using var sized = new WorkerEmbeddingModel(activator, Config("another-model") with { Dimensions = 384 });

        var otherModel =
            await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
                model.EmbedAsync(["a fact's text"], EmbedRole.Passage, Ct));
        var otherSize =
            await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
                sized.EmbedAsync(["a fact's text"], EmbedRole.Passage, Ct));

        Assert.Contains("serves model 'another-model', this hub is configured for 'fake-model-1'", otherModel.Message);
        Assert.Contains("vectors of 32 values, Embedding:Dimensions says 384", otherSize.Message);
        Assert.Empty(inProcess.Calls);
    }

    [Fact]
    public async Task NoWorkerOnThePipe_IsUnavailable_NotAnotherFailure()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        // the launcher says the pipe is open and nobody serves it: the connect fails, as when a worker dies between the look and the call
        // the connect waits for nobody: a short bound says the same as the 5 s default
        var config = Config() with
        {
            CallTimeout = TimeSpan.FromSeconds(30),
            ConnectTimeout = TimeSpan.FromMilliseconds(200)
        };
        await using var activator = RealTimeActivator(new FakeLauncher(), config);
        using var model = new WorkerEmbeddingModel(activator, config);

        await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
            model.EmbedAsync(["a fact's text"], EmbedRole.Passage, Ct));
    }

    [Fact]
    public async Task NewProcess_SaysWhoItIsAgain()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        var first = new HashModel();
        var second = new HashModel("another-model");
        var models = new Queue<IEmbeddingModel>([first, second]);
        // the fake clock skips the pause before the second start; the long ready time keeps the pumped clock from giving up
        var config = Config() with { RecycleAfterTimeouts = 1, Ready = TimeSpan.FromHours(1) };
        await using var inProcess = new InProcessLauncher(first)
        { Host = pipe => TestWorker.Start(models.Dequeue(), pipe: pipe) };
        await using var activator = Activator(new LatePipeLauncher(inProcess), config);
        using var model = new WorkerEmbeddingModel(activator, config);
        await PumpedAsync(model.EmbedAsync(["one"], EmbedRole.Passage, Ct), "the first worker's answer");

        // the worker is recycled and started again; the new process serves another model, and must say so before it gets a text
        using (var lease = await activator.UseAsync(Ct))
        {
            await activator.TimedOutAsync(lease);
        }

        _time.Advance(WorkerActivator.FirstPause);
        var again = model.EmbedAsync(["two"], EmbedRole.Passage, Ct);
        var refused = await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
            PumpedAsync(again, "the second worker's refusal"));

        Assert.Contains("serves model 'another-model'", refused.Message);
        Assert.Equal(2, activator.Starts);
        Assert.Empty(second.Calls);
    }
}
