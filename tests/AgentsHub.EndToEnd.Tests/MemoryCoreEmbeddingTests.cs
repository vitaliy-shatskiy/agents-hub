using AgentsHub.Core;
using AgentsHub.Core.Embedding;
using AgentsHub.Scheduling;
using AgentsHub.Search.Embeddings;
using AgentsHub.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The embedding wiring over the real fact store, with the worker's host in this process.</summary>
public sealed class MemoryCoreEmbeddingTests : MemoryCoreTestBase
{
    private Dictionary<string, string?> EmbeddingOn(string? powerFlag = null, bool modelDir = true)
    {
        var dir = Path.Combine(Root, "model");
        if (modelDir)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, EmbeddingModelDirectory.ModelFile), "not an onnx model");
            File.WriteAllText(Path.Combine(dir, EmbeddingModelDirectory.VocabFile), "[PAD]\n[UNK]\n[CLS]\n[SEP]\n");
        }

        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Embedding:Enabled"] = "true",
            ["Embedding:ModelDir"] = modelDir ? dir : null,
            ["Embedding:ModelName"] = "fake-model-1",
            ["Embedding:WorkerPipePrefix"] = $"agents-hub-test-indexer-{Guid.NewGuid():N}",
            ["Embedding:WorkerPath"] = Path.Combine(Root, "no-worker", EmbeddingConfig.WorkerFile),
            ["Embedding:BatchSize"] = "2",
            // the test runs the job itself
            ["Embedding:RefreshMinutes"] = "0",
            ["Embedding:PowerFlagPath"] = powerFlag
        };
    }

    /// <summary>A null launcher means the real one.</summary>
    private async Task<ServiceProvider> StartEmbeddingAsync(Dictionary<string, string?> embedding,
        IWorkerLauncher? launcher)
    {
        var s = await StartAsync(extra: embedding);
        if (launcher is null)
            return s;
        // the same services over the same database, the worker's launcher replaced
        await s.DisposeAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Hub:DataPath"] = DbPath,
            ["Hub:PipeName"] = $"agents-hub-test-{Guid.NewGuid():N}",
            ["Memory:Enabled"] = "true", ["Graph:Enabled"] = "true", ["Search:Enabled"] = "true",
            ["Scheduling:Enabled"] = "true",
            ["Memory:Roots:0:Path"] = MemoryDir, ["Memory:Roots:0:Org"] = "Personal",
            ["Memory:Roots:0:ProjectKey"] = "DM",
            ["Memory:Roots:0:RepoPath"] = Repo, ["Memory:CheckRoots:0"] = Repo
        }).AddInMemoryCollection(embedding).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        Program.AddHubServices(services, config);
        services.AddSingleton<ICallerIdentity>(new FixedCaller { Owner = true });
        services.AddSingleton(launcher);
        Provider = services.BuildServiceProvider();
        await Migration(Provider).StartingAsync(Ct);
        return Provider;
    }

    private async Task AddFactsAsync(IServiceProvider s, params string[] texts)
    {
        foreach (var text in texts)
            await Memory(s).FactAdd(new FactAddRequest { Envelope = Owner, Type = "project", Text = text }, Call());
    }

    [Fact]
    public async Task Prefixes_TheRefreshAndTheIndexUseOneKey_FindUsesTheVectors()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the worker listens on a Windows named pipe");
        // a worker started with the prefixes answers with the key they form; the vectors are stored under it, and the index reads them
        var key = new EmbeddingRecipe(QueryPrefix: "query: ", PassagePrefix: "passage: ").KeyFor("fake-model-1");
        Assert.StartsWith("fake-model-1#", key, StringComparison.Ordinal);
        var model = new HashModel(key);
        await using var launcher = new InProcessLauncher(model);
        var embedding = EmbeddingOn();
        embedding["Embedding:QueryPrefix"] = "query: ";
        embedding["Embedding:PassagePrefix"] = "passage: ";
        var s = await StartEmbeddingAsync(embedding, launcher);
        await AddFactsAsync(s, "The pipe ACL admits the owner only.", "The kettle is descaled monthly.");

        Assert.Equal("2 facts embedded", (await s.GetRequiredService<EmbedJob>().RunAsync(null, Ct)).Detail);
        var found = await Memory(s)
            .FindAll(new FindAllRequest { Envelope = Owner, Query = "The kettle is descaled monthly." }, Call());

        Assert.Equal(2, await ScalarAsync("SELECT count(*) FROM mem_FactEmbedding WHERE Model LIKE 'fake-model-1#%'"));
        Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM mem_FactEmbedding WHERE Model = 'fake-model-1'"));
        Assert.True(found.VectorsUsed); // the index found the key's vectors
        Assert.Equal([EmbedRole.Passage, EmbedRole.Query], model.Roles);
    }

    [Fact]
    public async Task EmbeddingOn_TheCoreStartsItsWorker_FactsGetVectors_InBatches_FindUsesThem()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the worker listens on a Windows named pipe");
        var model = new HashModel();
        await using var launcher = new InProcessLauncher(model);
        var s = await StartEmbeddingAsync(EmbeddingOn(), launcher);
        await AddFactsAsync(s, "The pipe ACL admits the owner only.", "The kettle is descaled monthly.",
            "Builds run with nice on the shared machine.");

        var outcome = await s.GetRequiredService<EmbedJob>().RunAsync(null, Ct);

        Assert.Equal("3 facts embedded", outcome.Detail);
        Assert.Equal(3, await ScalarAsync("SELECT count(*) FROM mem_FactEmbedding WHERE Model = 'fake-model-1'"));
        Assert.Equal([2, 1], model.Calls.Select(c => c.Count)); // Embedding:BatchSize
        var found = await Memory(s)
            .FindAll(new FindAllRequest { Envelope = Owner, Query = "The pipe ACL admits the owner only." }, Call());
        Assert.True(found.VectorsUsed);
        // the query is the fact's own text: the index's cosine, near 1 after its int8 rounding, rides the hit
        var same = found.Hits.Single(h => string.Equals(h.Title, "The pipe ACL admits the owner only.", StringComparison.Ordinal));
        Assert.True(same.HasCosine);
        Assert.InRange(same.Cosine, 0.98, 1.01);
        // the scheduler knows the embed job's kind, and the pump is off at 0 minutes
        await s.GetRequiredService<IHubJobs>()
            .UpsertAsync("embed", "embed", "0 0/5 * * * ?", null, ChangeContext.Owner, Ct);
        Assert.DoesNotContain(s.GetServices<IHostedService>(), h => string.Equals(h.GetType().Name, "EmbeddingPump", StringComparison.Ordinal));
        Assert.Equal(1, s.GetRequiredService<WorkerActivator>().Starts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmbeddingOn_TheSchedulerOwnsTheEmbedJob_ThePumpRunsOnlyWithoutIt(bool scheduling)
    {
        var embedding = EmbeddingOn();
        embedding["Embedding:RefreshMinutes"] = "5";
        embedding["Scheduling:Enabled"] = scheduling ? "true" : "false";
        var s = await StartAsync(extra: embedding);

        var hosted = s.GetServices<IHostedService>().ToList();
        // one of the two runs the embed job, never both
        Assert.Equal(scheduling ? 0 : 1, hosted.Count(h => h is EmbeddingPump));
        Assert.Equal(scheduling ? 1 : 0, hosted.Count(h => h is SchedulerService));
        if (scheduling)
            Assert.Contains(
                SchedulerService.Seeds(s.GetRequiredService<HubFeatures>(), s.GetRequiredService<MemoryConfig>()),
                j => string.Equals(j.Kind, "embed", StringComparison.Ordinal));
        else
            Assert.Null(s.GetService<IHubJobs>());
    }

    [Fact]
    public async Task
        EmbeddingOn_PowerFlagUnreadableOrEmergency_NothingIsEmbedded_FindStartsNoWorker_EcoAndNormalEmbed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the worker listens on a Windows named pipe");
        var flag = Path.Combine(Root, "power-mode.json");
        await File.WriteAllTextAsync(flag, "{ not json", Ct);
        var model = new HashModel();
        await using var launcher = new InProcessLauncher(model);
        var s = await StartEmbeddingAsync(EmbeddingOn(flag), launcher);
        await AddFactsAsync(s, "The kettle is descaled monthly.");
        var job = s.GetRequiredService<EmbedJob>();

        Assert.Equal("paused (emergency or unreadable flag), 1 pending", (await job.RunAsync(null, Ct)).Detail);
        await File.WriteAllTextAsync(flag, """{"mode": "emergency"}""", Ct);
        Assert.Equal("paused (emergency or unreadable flag), 1 pending", (await job.RunAsync(null, Ct)).Detail);
        // emergency mode: find runs without vectors and starts no local model
        Assert.False((await Memory(s).FindAll(new FindAllRequest { Envelope = Owner, Query = "kettle" }, Call()))
            .VectorsUsed);
        Assert.Empty(model.Calls);
        Assert.Empty(launcher.Pipes);
        Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM mem_FactEmbedding"));

        // eco mode does not pause the embedding
        await File.WriteAllTextAsync(flag, """{"mode": "eco", "source": "station"}""", Ct);
        Assert.Equal("1 facts embedded", (await job.RunAsync(null, Ct)).Detail);
        Assert.True((await Memory(s).FindAll(new FindAllRequest { Envelope = Owner, Query = "kettle" }, Call()))
            .VectorsUsed);
    }

    [Fact]
    public async Task EmbeddingOn_NoModelDirectory_FindAnswersWithoutVectors_TheJobSaysUnavailable_NothingStarts()
    {
        var s = await StartAsync(extra: EmbeddingOn(modelDir: false));
        await AddFactsAsync(s, "The kettle is descaled monthly.");

        var found = await Memory(s).FindAll(new FindAllRequest { Envelope = Owner, Query = "kettle" }, Call());
        var job = await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
            s.GetRequiredService<EmbedJob>().RunAsync(null, Ct));

        Assert.False(found.VectorsUsed);
        Assert.Contains(found.Hits, h => h.Snippet.Contains("kettle", StringComparison.Ordinal));
        Assert.Contains("no model directory is configured", job.Message);
        Assert.Equal(0, s.GetRequiredService<WorkerActivator>().Starts);
        Assert.Equal(1, await ScalarAsync("SELECT count(*) FROM mem_Fact"));
        Assert.Equal(0, await ScalarAsync("SELECT count(*) FROM mem_FactEmbedding"));
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName(DbPath)!, "vectors")));
    }

    [Fact]
    public async Task EmbeddingOn_WorkerFailsTheQuery_FindFallsBackWithoutVectors()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the worker listens on a Windows named pipe");
        var model = new HashModel { Script = _ => throw new InvalidOperationException("the model broke") };
        await using var launcher = new InProcessLauncher(model);
        var s = await StartEmbeddingAsync(EmbeddingOn(), launcher);
        await AddFactsAsync(s, "The kettle is descaled monthly.");

        var found = await Memory(s).FindAll(new FindAllRequest { Envelope = Owner, Query = "kettle" }, Call());

        Assert.False(found.VectorsUsed);
        Assert.Contains(found.Hits, h => h.Snippet.Contains("kettle", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmbeddingOn_ABulkBatchInFlight_FindAnswersWithinTheCliDeadline_SaysWhy()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the worker listens on a Windows named pipe");
        var model = new HashModel();
        await using var launcher = new InProcessLauncher(model);
        var s = await StartEmbeddingAsync(EmbeddingOn(), launcher);
        var job = s.GetRequiredService<EmbedJob>();
        await AddFactsAsync(s, "The kettle is descaled monthly.");
        Assert.Equal("1 facts embedded", (await job.RunAsync(null, Ct)).Detail);
        // the next bulk batch holds the worker's model (one call at a time) until released
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        model.Script = t =>
        {
            if (t.Contains("toaster", StringComparison.Ordinal))
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(60));
            }

            return null;
        };
        await AddFactsAsync(s, "The toaster is unplugged at night.");
        var bulk = Task.Run(() => job.RunAsync(null, Ct), Ct);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(30), Ct));

        // the batch is released only after find answered: a find that waited for it would never answer
        var finding = Memory(s).FindAll(new FindAllRequest { Envelope = Owner, Query = "kettle" }, Call());
        await Poll.UntilAsync(() => finding.IsCompleted, "find to answer while the bulk batch holds the model",
            TestTimeouts.Hang, Ct);
        Assert.False(bulk.IsCompleted);
        var found = await finding;
        release.Set();
        await bulk.WaitAsync(TestTimeouts.Hang, Ct);

        // the query's own budget (2 s by default) ends inside the CLI's 5 s deadline; the reason below proves that budget, not
        // the batch, ended the query
        Assert.False(found.VectorsUsed);
        Assert.Contains("not embedded within 2 s", found.NoVectorsReason, StringComparison.Ordinal);
        Assert.Contains(found.Hits, h => h.Snippet.Contains("kettle", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmbeddingOn_APromptsPush_StartsTheWorkerInTheBackground_AToolsPushDoesNot()
    {
        // a worker that never opens its pipe: the rpc answers all the same, it never waits for it
        var launcher = new LoadingLauncher(new HashModel());
        var s = await StartEmbeddingAsync(EmbeddingOn(), launcher);
        var activator = s.GetRequiredService<WorkerActivator>();
        var m = Memory(s);

        await m.Push(new PushRequest { Envelope = Owner, Paths = { Path.Combine(Repo, "nothing-links-here.cs") } },
            Call());
        await activator.Warming;
        Assert.Empty(launcher.Pipes);

        await m.Push(new PushRequest { Envelope = Owner, StartsTurn = true }, Call());

        await EventuallyStartedAsync(activator);
        Assert.Single(launcher.Pipes);
    }

    [Fact]
    public async Task EmbeddingOn_ASessionStart_StartsTheWorkerInTheBackground()
    {
        var launcher = new LoadingLauncher(new HashModel());
        var s = await StartEmbeddingAsync(EmbeddingOn(), launcher);
        // the hub's service as the server builds it
        var hub = ActivatorUtilities.CreateInstance<HubGrpcService>(s);

        await hub.SessionStart(new SessionStartRequest { Envelope = Owner }, Call());

        await EventuallyStartedAsync(s.GetRequiredService<WorkerActivator>());
        Assert.Single(launcher.Pipes);
    }

    /// <summary>The worker never opens its pipe, so the warm-up that started it still waits.</summary>
    private static async Task EventuallyStartedAsync(WorkerActivator activator)
    {
        await Poll.UntilAsync(() => activator.Starts != 0, "the worker's start", TestTimeouts.Hang, Ct);
        Assert.Equal(1, activator.Starts);
        Assert.True(activator.Awake);
        Assert.False(activator.Warming.IsCompleted);
    }

    [Fact]
    public async Task EmbeddingOn_AnotherProcessHoldsTheWorkerPipeName_ItGetsNoText()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the worker listens on a Windows named pipe");
        // a server the core did not start, on the pipe name of the config: it must never be sent a fact's text
        var embedding = EmbeddingOn();
        var squatter = new HashModel();
        await using var worker = await TestWorker.StartAsync(squatter, pipe: embedding["Embedding:WorkerPipePrefix"]);
        var s = await StartAsync(extra: embedding);
        await AddFactsAsync(s, "The kettle is descaled monthly.");

        await Assert.ThrowsAsync<EmbeddingUnavailableException>(() =>
            s.GetRequiredService<EmbedJob>().RunAsync(null, Ct));
        await Memory(s).FindAll(new FindAllRequest { Envelope = Owner, Query = "kettle" }, Call());

        Assert.Empty(squatter.Calls);
    }
}
