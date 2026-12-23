using AgentsHub.Core;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The hub start gives colour slots; its start-up steps run in registration order.</summary>
public sealed class ColourSlotStartTests : IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-slots-").FullName;
    private readonly List<ServiceProvider> _services = [];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string DbPath => Path.Combine(_root, "data", "hub.db");

    public async ValueTask DisposeAsync()
    {
        foreach (var s in _services)
            await s.DisposeAsync();
        TempDirs.DeleteTree(_root);
    }

    private ServiceProvider Build(string? swap)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Hub:DataPath"] = DbPath,
            ["Hub:PipeName"] = $"agents-hub-test-{Guid.NewGuid():N}",
            ["Hub:Swap"] = swap
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        Program.AddHubServices(services, config);
        var provider = services.BuildServiceProvider();
        _services.Add(provider);
        return provider;
    }

    private static IHostedLifecycleService Step(IServiceProvider s, string name)
    {
        return (IHostedLifecycleService)s.GetServices<IHostedService>().Single(h => h.GetType().Name == name);
    }

    private static bool HasStep(IServiceProvider s, string name)
    {
        return s.GetServices<IHostedService>().Any(h => h.GetType().Name == name);
    }

    [Fact]
    public async Task Start_GivesConfirmedProjectsSlots_InIdOrder_UnconfirmedNone()
    {
        var hub = Build(null);
        await Step(hub, "HubMigration").StartingAsync(Ct);
        var ubt = hub.GetRequiredService<IUbtService>();
        var agent = new ChangeContext("s1", null, null, "a1", null);
        await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "PB", "b"), ChangeContext.Owner, Ct);
        await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "PA", "a"), ChangeContext.Owner, Ct);
        await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "PC", "by agent"), agent, Ct);
        await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "PD", "d"), ChangeContext.Owner, Ct);
        // projects from a hub before colour slots
        await using (var conn = HubDb.Open(new HubDbOptions { Path = DbPath }, false))
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE ubt_Project SET Colour = NULL";
            await cmd.ExecuteNonQueryAsync(Ct);
        }

        await Step(hub, "ColourSlotStart").StartingAsync(Ct);

        var slots = (await ubt.ProjectsAsync(Ct)).OrderBy(p => p.Id).Select(p => (p.Key, p.ColourSlot));
        Assert.Equal([("PB", 1), ("PA", 2), ("PC", (int?)null), ("PD", 3)], slots);
        Assert.True(Array.IndexOf([.. hub.GetServices<IHostedService>().Select(h => h.GetType().Name)],
                        "ColourSlotStart")
                    > Array.IndexOf([.. hub.GetServices<IHostedService>().Select(h => h.GetType().Name)],
                        "HubMigration"));
    }

    [Fact]
    public void SwapPrivateStart_SkipsTheSlots()
    {
        var swap = Build(new string('a', 32));
        var normal = Build(null);

        Assert.False(HasStep(swap, "ColourSlotStart"));
        Assert.True(HasStep(normal, "ColourSlotStart"));
    }
}
